using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/reports/me"), Tags("Reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PersonalReportsController(LibraryReports library) : ControllerBase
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
        return Ok(await library.ReadAsync(int.Parse(subject, CultureInfo.InvariantCulture), filter, ct));
    }
}
