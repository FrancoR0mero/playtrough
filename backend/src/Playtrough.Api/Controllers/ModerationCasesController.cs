using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.Services;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireModerator), Route("api/moderation/cases"), Tags("Reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class ModerationCasesController(ModerationQueue queue, ModerationResolution resolution) : ControllerBase
{
    /// <summary>Consultar la cola ordenada por prioridad y antigüedad.</summary>
    /// <remarks>Sin filtro de estado incluye casos abiertos, en revisión y con apelaciones pendientes.</remarks>
    [HttpGet]
    [ProducesResponseType(typeof(ModerationPage<ModerationCaseSummary>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ModerationPage<ModerationCaseSummary>>> List([FromQuery] ModerationCaseListRequest request, CancellationToken ct)
        => ModeratorId() is { } moderator ? Ok(await queue.ListAsync(moderator, request, ct)) : Challenge();

    /// <summary>Consultar un caso con sus reportes y la evidencia capturada.</summary>
    [HttpGet("{id:long:min(1)}")]
    [ProducesResponseType(typeof(ModerationCaseDetail), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ModerationCaseDetail>> Detail(long id,
        [FromQuery] ModerationPageRequest request, CancellationToken ct)
    {
        if (ModeratorId() is not { } moderator) return Challenge();
        var detail = await queue.DetailAsync(moderator, id, request, ct);
        return detail is null ? NotFound() : Ok(detail);
    }

    /// <summary>Reclamar un caso abierto con el token de concurrencia vigente.</summary>
    [HttpPost("{id:long:min(1)}/claim")]
    [ProducesResponseType(typeof(ModerationCaseClaim), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationCaseClaim>> Claim(long id,
        ClaimModerationCaseRequest request, CancellationToken ct)
    {
        if (ModeratorId() is not { } moderator) return Challenge();
        if (request.ConcurrencyToken == Guid.Empty)
        {
            ModelState.AddModelError("concurrencyToken", "Indicá el token de concurrencia del caso.");
            return ValidationProblem(ModelState);
        }

        var result = await queue.ClaimAsync(moderator, id, request.ConcurrencyToken, ct);
        if (result.Claim is { } claimed) return Ok(claimed);
        if (!result.Exists) return NotFound();
        return Problem(statusCode: StatusCodes.Status409Conflict, title: "El caso cambió o ya fue reclamado.",
            extensions: new Dictionary<string, object?> { ["code"] = "moderation_case_conflict" });
    }

    /// <summary>Resolver un caso propio reclamado o restaurar el contenido de una decisión previa.</summary>
    [HttpPost("{id:long:min(1)}/resolve")]
    [ProducesResponseType(typeof(ModerationResolutionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationResolutionDto>> Resolve(long id, ResolveModerationCaseRequest request, CancellationToken ct)
    {
        if (ModeratorId() is not { } moderator) return Challenge();
        var action = request.Action switch
        {
            "hide" => (ModerationAction?)ModerationAction.Hide,
            "dismiss" => ModerationAction.Dismiss,
            "warn" => ModerationAction.Warn,
            "restore" => ModerationAction.Restore,
            _ => null,
        };
        var reason = PlainText.Sanitize(request.Reason);
        if (request.ConcurrencyToken == Guid.Empty)
            ModelState.AddModelError("concurrencyToken", "Indicá el token de concurrencia del caso.");
        if (action is null) ModelState.AddModelError("action", "Elegí una acción de moderación válida.");
        if (reason is null || reason.EnumerateRunes().Count() > 500)
            ModelState.AddModelError("reason", "Ingresá un motivo de hasta 500 caracteres.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await resolution.ResolveAsync(id, moderator, request.ConcurrencyToken, action!.Value, reason!, ct);
        if (result.Resolution is { } decision) return Ok(decision);
        if (result.Conflict is not { } code) return NotFound();
        var title = code switch
        {
            "moderation_content_changed" => "El contenido cambió desde que se reportó.",
            "moderation_content_unavailable" => "El contenido reportado ya no está disponible.",
            _ => "El caso cambió o la acción ya no está disponible.",
        };
        return Problem(statusCode: StatusCodes.Status409Conflict, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }

    private int? ModeratorId() => JwtHubUserIdProvider.GetUserId(User) is { } subject
        ? int.Parse(subject, CultureInfo.InvariantCulture) : null;
}
