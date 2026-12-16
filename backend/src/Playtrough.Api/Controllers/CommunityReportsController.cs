using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Implementations;
using Playtrough.Api.Services.Reports;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/reports/games"), Tags("Reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CommunityReportsController(GameTrendReports trends, TimeProvider clock) : ControllerBase
{
    /// <summary>Consultar los diez juegos más agregados a bibliotecas públicas en el período.</summary>
    /// <remarks>Compara dos períodos consecutivos de igual duración en UTC. Por defecto usa los últimos 30 días.</remarks>
    [HttpGet("trending")]
    public async Task<ActionResult<GameTrendsReportDto>> Trending([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (ReportPeriod.Resolve(query, clock, defaultDays: 30) is not { } range)
        {
            ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy, con la fecha inicial primero.");
            return ValidationProblem(ModelState);
        }

        var previousFrom = range.From.AddDays(-(range.To.DayNumber - range.From.DayNumber + 1));
        if (previousFrom < ReportPeriod.Earliest)
        {
            ModelState.AddModelError("range", "El período anterior también debe comenzar en 1970 o más adelante.");
            return ValidationProblem(ModelState);
        }
        return await trends.ReadAsync(int.Parse(subject, CultureInfo.InvariantCulture), previousFrom, range.From, range.To, ct);
    }

    /// <summary>Descargar la comparación de juegos en tendencia en CSV o PDF.</summary>
    [HttpGet("trending/export")]
    public Task<IActionResult> ExportTrending([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Trending(query, ct), format, ReportDocument.GameTrends, this, clock.GetUtcNow(), ct);
}
