using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Route("api/plans"), Tags("Subscriptions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SubscriptionPlansController(SubscriptionCatalog catalog) : ControllerBase
{
    /// <summary>Consultar el catálogo vigente de planes de Playtrough.</summary>
    /// <remarks>Un precio nulo indica que todavía no se publicó un precio para el plan.</remarks>
    [HttpGet, AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<SubscriptionPlanDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SubscriptionPlanDto>>> List(CancellationToken ct)
        => Ok(await catalog.ListAsync(ct));
}
