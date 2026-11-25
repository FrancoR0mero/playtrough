using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Subscriptions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StartSubscriptionCheckout([Range(1, int.MaxValue)] int PlanVersion, Guid IdempotencyKey);

public sealed record SubscriptionCheckoutDto(string Status, string? CheckoutUrl);
