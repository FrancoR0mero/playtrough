namespace Playtrough.Api.Subscriptions;

public interface ISubscriptionPaymentGateway
{
    Task<ProviderSubscription> CreateAsync(SubscriptionCheckoutTerms terms, CancellationToken ct);
    Task<ProviderSubscription?> FindAsync(SubscriptionCheckoutTerms terms, CancellationToken ct);
}

public sealed record SubscriptionCheckoutTerms(string Reference, string PayerEmail, decimal Price, string Currency);
public sealed record ProviderSubscription(string Id, string Status, string? CheckoutUrl);

internal sealed class SubscriptionGatewayException(bool rejected = false)
    : Exception("Mercado Pago checkout could not be verified.")
{
    internal bool Rejected { get; } = rejected;
}
