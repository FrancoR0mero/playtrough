using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Hubs;
using Playtrough.Api.Middleware;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/subscriptions"), Tags("Subscriptions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountSubscriptionsController(AccountSubscriptions subscriptions) : ControllerBase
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
}
