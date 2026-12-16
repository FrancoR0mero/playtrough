using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Hubs;
using Playtrough.Api.Middleware;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/payments"), Tags("Subscriptions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountPaymentsController(PaymentHistory history) : ControllerBase
{
    /// <summary>Consultar el historial de pagos de la cuenta autenticada.</summary>
    /// <remarks>Las fechas se aplican al inicio del período en UTC y son inclusivas. Conservá los filtros al usar nextCursor.</remarks>
    [HttpGet("me"), AllowWhileSuspended]
    [ProducesResponseType(typeof(PaymentHistoryPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PaymentHistoryPageDto>> Mine([FromQuery] PaymentHistoryQuery filters, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (!PaymentHistory.SupportsStatus(filters.Status))
            ModelState.AddModelError("status", "Elegí un estado de pago válido.");
        if (filters.From > filters.To)
            ModelState.AddModelError("to", "La fecha final debe ser igual o posterior a la inicial.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var page = await history.ListAsync(int.Parse(subject, CultureInfo.InvariantCulture), filters, ct);
        if (page is not null) return Ok(page);
        ModelState.AddModelError("cursor", "El cursor no es válido para esta cuenta y estos filtros.");
        return ValidationProblem(ModelState);
    }
}
