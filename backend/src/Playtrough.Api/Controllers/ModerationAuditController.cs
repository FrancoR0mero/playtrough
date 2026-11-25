using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireAdmin), Route("api/admin/moderation/decisions"), Tags("Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class ModerationAuditController(ModerationAudit audit) : ControllerBase
{
    /// <summary>Consultar el historial de decisiones de moderación por fecha, acción, actor, caso u origen.</summary>
    /// <remarks>El rango de fechas se interpreta en UTC e incluye ambos días.</remarks>
    [HttpGet]
    [ProducesResponseType(typeof(ModerationPage<ModerationAuditItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ModerationPage<ModerationAuditItem>>> List([FromQuery] ModerationAuditRequest request, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (request.From > request.To)
        {
            ModelState.AddModelError("to", "La fecha final debe ser igual o posterior a la inicial.");
            return ValidationProblem(ModelState);
        }
        return Ok(await audit.ListAsync(int.Parse(subject, CultureInfo.InvariantCulture), request, ct));
    }
}
