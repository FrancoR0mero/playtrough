using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Moderation;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireAdmin), Route("api/admin/moderation/analyses"), Tags("Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TextModerationOperationsController(TextModerationOperations operations) : ControllerBase
{
    /// <summary>Consultar el estado y los intentos de análisis de texto.</summary>
    [HttpGet]
    public async Task<ActionResult<ModerationPage<ModerationAnalysisItem>>> List([FromQuery] ModerationAnalysisRequest request, CancellationToken ct)
        => Ok(await operations.ListAsync(request, ct));

    /// <summary>Reencolar un análisis fallido de una versión vigente del contenido.</summary>
    [HttpPost("{id:long:min(1)}/requeue")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Requeue(long id, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        var error = await operations.RequeueAsync(id, int.Parse(subject, CultureInfo.InvariantCulture), ct);
        if (error is null) return NoContent();
        if (error == "moderation_analysis_not_found") return NotFound();
        return Problem(statusCode: StatusCodes.Status409Conflict,
            title: error == "moderation_analysis_stale" ? "La versión del contenido ya no está disponible." : "El análisis no está en estado fallido.",
            extensions: new Dictionary<string, object?> { ["code"] = error });
    }
}
