using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Hubs;
using Playtrough.Api.Middleware;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Route("api/terms"), Tags("Auth"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TermsController(TermsService terms) : ControllerBase
{
    /// <summary>Consultar los términos y la política de privacidad disponibles para el registro.</summary>
    [HttpGet, AllowAnonymous]
    public TermsDocument Read() => terms.Document();

    /// <summary>Aceptar la versión publicada de los términos con la cuenta autenticada.</summary>
    [HttpPost("accept"), Authorize, AllowWithoutTerms]
    public async Task<IActionResult> Accept(AcceptTermsRequest request, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (terms.Version is not { } version || !string.Equals(version, request.Version, StringComparison.Ordinal))
            return Problem(statusCode: 409, title: "Volvé a consultar los Términos y Condiciones vigentes.",
                extensions: new Dictionary<string, object?> { ["code"] = "terms_version_changed" });
        await terms.AcceptAsync(int.Parse(subject, CultureInfo.InvariantCulture), version, ct);
        return NoContent();
    }
}

public sealed record AcceptTermsRequest([Required, StringLength(64)] string Version);
