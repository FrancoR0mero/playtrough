using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize(Policy = AppPolicies.RequireAdmin), Route("api/admin/reports"), Tags("Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class AdminReportsController(UserActivityReports users, ModerationMetricsReports moderation,
    SubscriptionMetricsReports subscriptions, TimeProvider clock) : ControllerBase
{
    /// <summary>Consultar altas y usuarios activos de la plataforma por período.</summary>
    /// <remarks>Fechas inclusivas en UTC. Se cuentan usuarios distintos y el período admite hasta 366 días.</remarks>
    [HttpGet("users")]
    [ProducesResponseType(typeof(UserActivityReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<UserActivityReportDto>> Users([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return Ok(await users.ReadAsync(range.From, range.To, ct));
    }

    /// <summary>Consultar métricas de moderación de los casos creados en el período.</summary>
    /// <remarks>Fechas inclusivas en UTC. Incluye estados actuales, primer cierre e intervención de IA.</remarks>
    [HttpGet("moderation")]
    [ProducesResponseType(typeof(ModerationMetricsReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ModerationMetricsReportDto>> Moderation([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return Ok(await moderation.ReadAsync(range.From, range.To, ct));
    }

    /// <summary>Consultar actividad de suscripciones Premium y montos por moneda.</summary>
    /// <remarks>Fechas inclusivas en UTC. El acceso histórico se calcula al cierre del período.</remarks>
    [HttpGet("subscriptions")]
    [ProducesResponseType(typeof(SubscriptionMetricsReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SubscriptionMetricsReportDto>> Subscriptions([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (ReportPeriod.Resolve(query, clock) is not { } range) return InvalidRange();
        return Ok(await subscriptions.ReadAsync(range.From, range.To, ct));
    }

    private ActionResult InvalidRange()
    {
        ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy, con la fecha inicial primero.");
        return ValidationProblem(ModelState);
    }
}
