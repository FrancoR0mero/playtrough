using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Playtrough.Api.Subscriptions;

namespace Playtrough.Api.Controllers;

[ApiController, Route("api/webhooks/mercadopago"), Tags("Subscriptions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MercadoPagoWebhooksController(MercadoPagoWebhooks hooks, IOptions<SubscriptionCheckoutOptions> options, TimeProvider clock)
    : ControllerBase
{
    /// <summary>Verificar y guardar una notificación de prueba de Mercado Pago.</summary>
    [HttpPost, AllowAnonymous, RequestSizeLimit(16_384)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Receive([FromBody] JsonElement body, CancellationToken ct)
    {
        if (!options.Value.Enabled || string.IsNullOrWhiteSpace(options.Value.WebhookSecret))
            return Problem(statusCode: 503, title: "El webhook de Mercado Pago está deshabilitado.");
        var resource = Request.Query["data.id"];
        var requestId = Request.Headers["x-request-id"];
        var signature = Request.Headers["x-signature"];
        if (resource.Count != 1 || requestId.Count != 1 || signature.Count != 1
            || !MercadoPagoWebhookSignature.Verify(options.Value.WebhookSecret, signature.ToString(), requestId.ToString(),
                resource.ToString(), clock.GetUtcNow()))
            return Unauthorized();

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
            || !body.TryGetProperty("id", out var notification) || !body.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var id)
            || Identifier(id) != resource.ToString() || !MercadoPagoWebhookSignature.IsIdentifier(Identifier(notification)))
            return BadRequest();

        var topic = type.GetString()!;
        if (Request.Query.TryGetValue("type", out var queryType) && (queryType.Count != 1 || queryType.ToString() != topic))
            return BadRequest();
        if (body.TryGetProperty("live_mode", out var live) && live.ValueKind != JsonValueKind.False)
            return BadRequest();
        if (topic is "subscription_preapproval" or "subscription_authorized_payment" or "payment")
            await hooks.StoreAsync(topic, Identifier(notification)!, resource.ToString(), ct);
        return Ok();
    }

    private static string? Identifier(JsonElement item)
        => item.ValueKind switch
        {
            JsonValueKind.String => item.GetString(),
            JsonValueKind.Number => item.GetRawText(),
            _ => null,
        };
}
