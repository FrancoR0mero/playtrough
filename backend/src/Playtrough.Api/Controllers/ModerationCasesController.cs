using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireModerator), Route("api/moderation/cases"), Tags("Reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class ModerationCasesController(ModerationQueue queue) : ControllerBase
{
    /// <summary>Consultar la cola ordenada por prioridad y antigüedad.</summary>
    /// <remarks>Sin filtro de estado incluye casos abiertos y en revisión.</remarks>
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

    private int? ModeratorId() => JwtHubUserIdProvider.GetUserId(User) is { } subject
        ? int.Parse(subject, CultureInfo.InvariantCulture) : null;
}
