using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Middleware;
using Playtrough.Api.Models;
using Playtrough.Api.Services;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
public sealed class ModerationAppealsController(ModerationAppeals appeals, ModerationResolution resolution) : ControllerBase
{
    /// <summary>Consultar los ocultamientos del titular y el estado de sus solicitudes de revisión.</summary>
    [HttpGet("api/users/me/moderation"), Tags("Users"), AllowWhileSuspended]
    [ProducesResponseType(typeof(ModerationPage<AccountModerationItem>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ModerationPage<AccountModerationItem>>> List([FromQuery] ModerationPageRequest request, CancellationToken ct)
        => Actor() is { } owner ? Ok(await appeals.ListAsync(owner, request, ct)) : Challenge();

    /// <summary>Solicitar la revisión de un ocultamiento aplicado al contenido propio.</summary>
    [HttpPost("api/users/me/moderation/{decisionId:long:min(1)}/appeal"), Tags("Users"), AllowWhileSuspended]
    [ProducesResponseType(typeof(ModerationAppealSummary), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationAppealSummary>> Submit(long decisionId, SubmitModerationAppeal request, CancellationToken ct)
    {
        if (Actor() is not { } owner) return Challenge();
        var reason = Reason(request.Reason);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var result = await appeals.SubmitAsync(owner, decisionId, reason!, ct);
        if (result.Appeal is { } appeal) return StatusCode(StatusCodes.Status201Created, appeal);
        return result.Exists ? Problem(statusCode: 409, title: "Este ocultamiento ya no admite otra solicitud de revisión.",
            extensions: new Dictionary<string, object?> { ["code"] = "moderation_appeal_unavailable" }) : NotFound();
    }

    /// <summary>Resolver una apelación pendiente. Aceptarla restaura la versión oculta vigente.</summary>
    [HttpPost("api/moderation/cases/{id:long:min(1)}/appeal/review"), Tags("Reports"), Authorize(Policy = AppPolicies.RequireModerator)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Review(long id, ReviewModerationAppeal request, CancellationToken ct)
    {
        if (Actor() is not { } actor) return Challenge();
        if (request.ConcurrencyToken == Guid.Empty)
            ModelState.AddModelError("concurrencyToken", "Indicá el token de concurrencia del caso.");
        if (!request.Accept.HasValue) ModelState.AddModelError("accept", "Indicá el resultado de la revisión.");
        var reason = Reason(request.Reason);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var action = request.Accept == true ? ModerationAction.Restore : ModerationAction.ConfirmHide;
        var result = await resolution.ResolveAsync(id, actor, request.ConcurrencyToken, action, reason!, ct, reviewingAppeal: true);
        if (result.Resolution is not null) return NoContent();
        return result.Conflict is { } code ? Problem(statusCode: 409, title: "La revisión ya no está disponible o el contenido cambió.",
            extensions: new Dictionary<string, object?> { ["code"] = code }) : NotFound();
    }

    private string? Reason(string text)
    {
        var reason = PlainText.Sanitize(text);
        if (reason is null || reason.EnumerateRunes().Count() > 500)
            ModelState.AddModelError("reason", "Ingresá un motivo de hasta 500 caracteres.");
        return reason;
    }

    private int? Actor() => JwtHubUserIdProvider.GetUserId(User) is { } subject
        ? int.Parse(subject, CultureInfo.InvariantCulture) : null;
}
