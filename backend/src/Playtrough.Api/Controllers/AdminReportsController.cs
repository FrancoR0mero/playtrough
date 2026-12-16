using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Implementations;
using Playtrough.Api.Services.Reports;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireAdmin), Route("api/admin/reports"), Tags("Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class AdminReportsController(UserActivityReports users, ModerationMetricsReports moderation,
    SubscriptionMetricsReports subscriptions, OutcomeReports outcomes, TimeProvider clock) : ControllerBase
{
    /// <summary>Consultar altas y usuarios activos de la plataforma por período.</summary>
    /// <remarks>Fechas inclusivas en UTC. Se cuentan usuarios distintos y el período admite hasta 366 días.</remarks>
    [HttpGet("users")]
    [ProducesResponseType(typeof(UserActivityReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<UserActivityReportDto>> Users([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return await users.ReadAsync(range.From, range.To, ct);
    }

    /// <summary>Consultar métricas de moderación de los casos creados en el período.</summary>
    /// <remarks>Fechas inclusivas en UTC. Incluye estados actuales, primer cierre e intervención de IA.</remarks>
    [HttpGet("moderation")]
    [ProducesResponseType(typeof(ModerationMetricsReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ModerationMetricsReportDto>> Moderation([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return await moderation.ReadAsync(range.From, range.To, ct);
    }

    /// <summary>Consultar actividad de suscripciones Premium y montos por moneda.</summary>
    /// <remarks>Fechas inclusivas en UTC. El acceso histórico se calcula al cierre del período.</remarks>
    [HttpGet("subscriptions")]
    [ProducesResponseType(typeof(SubscriptionMetricsReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SubscriptionMetricsReportDto>> Subscriptions([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return await subscriptions.ReadAsync(range.From, range.To, ct);
    }

    /// <summary>Descargar las métricas de usuarios del período en CSV o PDF.</summary>
    [HttpGet("users/export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv", "application/pdf")]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> ExportUsers([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Users(query, ct), format, ReportDocument.Users, this, clock.GetUtcNow(), ct);

    /// <summary>Descargar las métricas de moderación del período en CSV o PDF.</summary>
    [HttpGet("moderation/export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv", "application/pdf")]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> ExportModeration([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Moderation(query, ct), format, ReportDocument.Moderation, this, clock.GetUtcNow(), ct);

    /// <summary>Descargar las métricas de suscripciones del período en CSV o PDF.</summary>
    [HttpGet("subscriptions/export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv", "application/pdf")]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> ExportSubscriptions([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Subscriptions(query, ct), format, ReportDocument.Subscriptions, this, clock.GetUtcNow(), ct);

    /// <summary>Consultar el embudo de suscripciones Premium del período.</summary>
    [HttpGet("premium-funnel")]
    public async Task<ActionResult<PremiumFunnelReportDto>> PremiumFunnel([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return await outcomes.PremiumFunnelAsync(range.From, range.To, ct);
    }

    /// <summary>Descargar el embudo de suscripciones Premium en CSV o PDF.</summary>
    [HttpGet("premium-funnel/export")]
    public Task<IActionResult> ExportPremiumFunnel([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(PremiumFunnel(query, ct), format, ReportDocument.PremiumFunnel, this, clock.GetUtcNow(), ct);

    /// <summary>Consultar el uso y las valoraciones de las recomendaciones del período.</summary>
    [HttpGet("recommendations")]
    public async Task<ActionResult<RecommendationUsefulnessReportDto>> RecommendationUsefulness(
        [FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return await outcomes.RecommendationUsefulnessAsync(range.From, range.To, ct);
    }

    /// <summary>Descargar el informe de recomendaciones en CSV o PDF.</summary>
    [HttpGet("recommendations/export")]
    public Task<IActionResult> ExportRecommendationUsefulness([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(RecommendationUsefulness(query, ct), format, ReportDocument.RecommendationUsefulness,
            this, clock.GetUtcNow(), ct);

    private ActionResult InvalidRange()
    {
        ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy, con la fecha inicial primero.");
        return ValidationProblem(ModelState);
    }
}
