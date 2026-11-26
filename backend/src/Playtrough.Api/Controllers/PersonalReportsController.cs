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

[ApiController, Authorize, Route("api/reports/me"), Tags("Reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PersonalReportsController(LibraryReports library, ActivityReports activity, TimeProvider clock) : ControllerBase
{
    /// <summary>Consultar estadísticas de la biblioteca de la cuenta autenticada.</summary>
    /// <remarks>Los años de lanzamiento son inclusivos. Un juego multigénero cuenta una vez por género y una vez en el total.</remarks>
    [HttpGet("library")]
    [ProducesResponseType(typeof(LibraryReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LibraryReportDto>> Library([FromQuery] LibraryReportQuery filter, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (filter.FromYear > filter.ToYear)
        {
            ModelState.AddModelError("toYear", "El año final debe ser igual o posterior al inicial.");
            return ValidationProblem(ModelState);
        }
        return await library.ReadAsync(int.Parse(subject, CultureInfo.InvariantCulture), filter, ct);
    }

    /// <summary>Consultar actividad mensual y rachas de la cuenta autenticada.</summary>
    /// <remarks>El período es inclusivo y admite hasta 366 días. Por defecto abarca los últimos 90 días UTC.</remarks>
    [HttpGet("activity")]
    [ProducesResponseType(typeof(ActivityReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ActivityReportDto>> Activity([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (ReportPeriod.Resolve(query, clock) is not { } range)
        {
            ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy, con la fecha inicial primero.");
            return ValidationProblem(ModelState);
        }
        return await activity.ReadAsync(int.Parse(subject, CultureInfo.InvariantCulture), range.From, range.To, ct);
    }

    /// <summary>Descargar las estadísticas filtradas en CSV o PDF.</summary>
    [HttpGet("library/export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv", "application/pdf")]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> ExportLibrary([FromQuery] LibraryReportQuery filter,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Library(filter, ct), format, report => ReportDocument.Library(report, filter),
            this, clock.GetUtcNow(), ct);

    /// <summary>Descargar la actividad y las rachas del período en CSV o PDF.</summary>
    [HttpGet("activity/export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv", "application/pdf")]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> ExportActivity([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Activity(query, ct), format, ReportDocument.Activity, this, clock.GetUtcNow(), ct);
}
