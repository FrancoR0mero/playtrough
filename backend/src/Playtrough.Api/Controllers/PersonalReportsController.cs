using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Implementations;
using Playtrough.Api.Services.Reports;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/reports/me"), Tags("Reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PersonalReportsController(LibraryReports library, ActivityReports activity, EntitlementService entitlements,
    OutcomeReports outcomes, ReviewEngagementReports engagement, TimeProvider clock) : ControllerBase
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

    /// <summary>Comparar la actividad personal con el período anterior de igual duración.</summary>
    [HttpGet("activity/comparison")]
    [ProducesResponseType(typeof(ActivityComparisonDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ActivityComparisonDto>> CompareActivity([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        var userId = int.Parse(subject, CultureInfo.InvariantCulture);
        var access = await entitlements.ResolveAsync(userId, ct);
        if (access.AccessEndsAt is not { } accessEnd ||
            !access.Benefits.Any(benefit => benefit.Key == PlanBenefit.ActivityComparison && benefit.IsAvailable))
            return ComparisonDenied();
        if (ReportPeriod.Resolve(query, clock) is not { } range)
        {
            ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy.");
            return ValidationProblem(ModelState);
        }
        var days = range.To.DayNumber - range.From.DayNumber + 1;
        var previousFrom = range.From.AddDays(-days);
        if (previousFrom < ReportPeriod.Earliest)
        {
            ModelState.AddModelError("range", "El período anterior también debe comenzar en 1970 o más adelante.");
            return ValidationProblem(ModelState);
        }
        var comparison = await activity.CompareAsync(userId, previousFrom, range.From, range.To, ct);
        var checkedAt = clock.GetUtcNow().UtcDateTime;
        if (accessEnd <= checkedAt) return ComparisonDenied();
        return new ActivityComparisonDto(comparison.Current, comparison.Previous, accessEnd, checkedAt);
    }

    private ObjectResult ComparisonDenied() => Problem(statusCode: StatusCodes.Status403Forbidden,
        title: "La comparación de actividad requiere acceso Premium vigente.",
        extensions: new Dictionary<string, object?> { ["code"] = "activity_comparison_unavailable" });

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

    /// <summary>Consultar el progreso de la biblioteca propia en el período.</summary>
    [HttpGet("library/progress")]
    public async Task<ActionResult<LibraryProgressReportDto>> LibraryProgress([FromQuery] ActivityReportQuery query, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (ReportPeriod.Resolve(query, clock) is not { } range)
        {
            ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy, con la fecha inicial primero.");
            return ValidationProblem(ModelState);
        }
        return await outcomes.LibraryProgressAsync(int.Parse(subject, CultureInfo.InvariantCulture), range.From, range.To, ct);
    }

    /// <summary>Descargar el progreso de la biblioteca propia en CSV o PDF.</summary>
    [HttpGet("library/progress/export")]
    public Task<IActionResult> ExportLibraryProgress([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(LibraryProgress(query, ct), format, ReportDocument.LibraryProgress, this, clock.GetUtcNow(), ct);

    /// <summary>Consultar las interacciones de las reseñas propias.</summary>
    [HttpGet("reviews")]
    public Task<ActionResult<ReviewEngagementReportDto>> Reviews([FromQuery] ActivityReportQuery query, CancellationToken ct)
        => ReadReviewReportAsync(query, global: false, ct);

    /// <summary>Consultar el ranking de interacción de reseñas visibles al usuario.</summary>
    [HttpGet("/api/reports/reviews")]
    public Task<ActionResult<ReviewEngagementReportDto>> ReviewRanking([FromQuery] ActivityReportQuery query, CancellationToken ct)
        => ReadReviewReportAsync(query, global: true, ct);

    private async Task<ActionResult<ReviewEngagementReportDto>> ReadReviewReportAsync(
        ActivityReportQuery query, bool global, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (ReportPeriod.Resolve(query, clock) is not { } range)
        {
            ModelState.AddModelError("range", "Elegí un período de hasta 366 días entre 1970 y hoy, con la fecha inicial primero.");
            return ValidationProblem(ModelState);
        }
        return await engagement.ReadAsync(int.Parse(subject, CultureInfo.InvariantCulture), global,
            query.From is null && query.To is null ? null : range, ct);
    }

    /// <summary>Descargar el informe de reseñas propias en CSV o PDF.</summary>
    [HttpGet("reviews/export")]
    public Task<IActionResult> ExportReviews([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(Reviews(query, ct), format, report => ReportDocument.ReviewEngagement(report, global: false),
            this, clock.GetUtcNow(), ct);

    /// <summary>Descargar el ranking de interacción de reseñas en CSV o PDF.</summary>
    [HttpGet("/api/reports/reviews/export")]
    public Task<IActionResult> ExportReviewRanking([FromQuery] ActivityReportQuery query,
        [FromQuery, RegularExpression(ReportExport.FormatPattern)] string format, CancellationToken ct)
        => ReportExport.FromAsync(ReviewRanking(query, ct), format, report => ReportDocument.ReviewEngagement(report, global: true),
            this, clock.GetUtcNow(), ct);
}
