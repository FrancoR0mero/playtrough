using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Moderation;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireAdmin), Route("api/admin/moderation/policy"), Tags("Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class TextModerationPolicyController(TextModerationPolicies policies) : ControllerBase
{
    /// <summary>Consultar la política vigente de análisis de texto.</summary>
    [HttpGet]
    public async Task<ActionResult<ModerationPolicySettings>> Current(CancellationToken ct)
        => Ok(await policies.CurrentAsync(ct));

    /// <summary>Consultar las versiones publicadas y la cuenta que registró cada cambio.</summary>
    [HttpGet("history")]
    public async Task<ActionResult<ModerationPage<ModerationPolicySnapshot>>> History([FromQuery] ModerationPageRequest request, CancellationToken ct)
        => Ok(await policies.HistoryAsync(request, ct));

    /// <summary>Publicar una versión de la política a partir de la versión vigente.</summary>
    [HttpPut]
    [ProducesResponseType(typeof(ModerationPolicySettings), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationPolicySettings>> Publish(UpdateModerationPolicy request, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        var thresholds = new Dictionary<string, TextModerationPolicy.CategoryThreshold>(StringComparer.Ordinal);
        for (var i = 0; i < request.Thresholds.Count; i++)
        {
            var item = request.Thresholds[i];
            var key = $"thresholds[{i}]";
            if (item?.Category is not { Length: > 0 and <= 64 } category || !char.IsAsciiLetterLower(category[0])
                || !category.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '/' or '-' or '_'))
            {
                ModelState.AddModelError($"{key}.category", "Ingresá el identificador de categoría en minúsculas.");
                continue;
            }
            var threshold = new TextModerationPolicy.CategoryThreshold(item.ReviewAt, item.HideAt);
            if (!TextModerationPolicy.IsValid(threshold))
                ModelState.AddModelError(key, "Ingresá al menos un umbral entre 0 y 1. El de ocultamiento debe ser mayor o igual al de revisión.");
            if (!thresholds.TryAdd(category, threshold))
                ModelState.AddModelError($"{key}.category", "Cada categoría puede aparecer una sola vez.");
        }
        if (request.AutomaticHideEnabled == true && !thresholds.Values.Any(item => item.HideAt.HasValue))
            ModelState.AddModelError("automaticHideEnabled", "Agregá al menos un umbral de ocultamiento para activar esa opción.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var result = await policies.PublishAsync(int.Parse(subject, CultureInfo.InvariantCulture), request, thresholds, ct);
        return result is not null ? Ok(result) : Problem(statusCode: StatusCodes.Status409Conflict,
            title: "Otra persona publicó una versión. Cargá la política vigente antes de guardar.",
            extensions: new Dictionary<string, object?> { ["code"] = "moderation_policy_conflict" });
    }
}
