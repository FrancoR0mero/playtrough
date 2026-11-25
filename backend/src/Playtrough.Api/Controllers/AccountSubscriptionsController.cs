using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Hubs;
using Playtrough.Api.Middleware;
using Playtrough.Api.Services.Implementations;
using Playtrough.Api.Subscriptions;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/subscriptions"), Tags("Subscriptions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountSubscriptionsController(AccountSubscriptions subscriptions, SubscriptionCheckout checkout) : ControllerBase
{
    /// <summary>Consultar la suscripción de la cuenta autenticada y su acceso vigente.</summary>
    [HttpGet("me"), AllowWhileSuspended]
    [ProducesResponseType(typeof(AccountSubscriptionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AccountSubscriptionDto>> Mine(CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        return Ok(await subscriptions.MineAsync(int.Parse(subject, CultureInfo.InvariantCulture), ct));
    }

    /// <summary>Iniciar o recuperar un checkout de prueba para la cuenta autenticada.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(SubscriptionCheckoutDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(SubscriptionCheckoutDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SubscriptionCheckoutDto>> Start(StartSubscriptionCheckout request, CancellationToken ct)
    {
        if (JwtHubUserIdProvider.GetUserId(User) is not { } subject) return Challenge();
        if (request.IdempotencyKey == Guid.Empty)
        {
            ModelState.AddModelError("idempotencyKey", "Indicá la clave de la solicitud.");
            return ValidationProblem(ModelState);
        }
        var result = await checkout.StartAsync(int.Parse(subject, CultureInfo.InvariantCulture), request, ct);
        if (result.Checkout is { } data) return data.Status == "ready" ? Ok(data) : Accepted(data);
        var (status, title) = result.Error switch
        {
            "checkout_disabled" => (503, "La contratación de prueba está deshabilitada."),
            "checkout_rejected" => (422, "Mercado Pago rechazó la solicitud de checkout."),
            "checkout_plan_changed" => (409, "La versión de Premium no está disponible para esta solicitud."),
            "checkout_email_required" => (409, "Confirmá el correo de tu cuenta para contratar."),
            _ => (409, "Ya tenés una suscripción en curso. Consultá Mi suscripción."),
        };
        return Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = result.Error });
    }
}
