using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.RateLimiting;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/reports"), Tags("Reports")]
[EnableRateLimiting(RateLimitPolicies.ReportsWrite)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
public sealed class ContentReportsController(ContentReportService reports) : ControllerBase
{
    /// <summary>Reportar una reseña, comentario, mensaje o perfil visible.</summary>
    /// <remarks>Envía el ID como texto o el nombre de usuario para un perfil. Un reenvío de la misma versión devuelve el recibo existente.</remarks>
    [HttpPost]
    [ProducesResponseType(typeof(ContentReportReceipt), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ContentReportReceipt>> Create(CreateContentReportRequest request, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        var type = request.ContentType switch
        {
            "review" => (ReportContentType?)ReportContentType.Review,
            "comment" => ReportContentType.Comment,
            "message" => ReportContentType.Message,
            "profile" => ReportContentType.Profile,
            _ => null,
        };
        var reason = request.Reason switch
        {
            "harassment" => (ReportReason?)ReportReason.Harassment,
            "hate" => ReportReason.Hate,
            "spam" => ReportReason.Spam,
            "other" => ReportReason.Other,
            _ => null,
        };
        if (!type.HasValue) ModelState.AddModelError("contentType", "Elegí un tipo de contenido válido.");
        if (!reason.HasValue) ModelState.AddModelError("reason", "Elegí un motivo válido.");
        if (type != ReportContentType.Profile &&
            (!long.TryParse(request.TargetId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0))
            ModelState.AddModelError("targetId", "Indicá un ID de contenido válido.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var receipt = await reports.ReportAsync(int.Parse(subject, CultureInfo.InvariantCulture),
            type!.Value, request.TargetId, reason!.Value, ct);
        return receipt is null ? NotFound() : Accepted(receipt);
    }
}
