namespace Playtrough.Api.Subscriptions;

public interface ISubscriptionConfirmationGateway
{
    Task<ProviderAgreement> GetAgreementAsync(string id, CancellationToken ct);
    Task<ProviderInvoice> GetInvoiceAsync(long id, CancellationToken ct);
    Task<IReadOnlyList<ProviderInvoice>> FindInvoicesAsync(string? agreementId, long? paymentId, CancellationToken ct);
    Task<ProviderPayment> GetPaymentAsync(long id, CancellationToken ct);
}

public sealed record ProviderAgreement(string Id, string Reference, string Status, long Version, long? PayerId,
    decimal Price, string Currency, DateTimeOffset? NextPaymentDate);

public sealed record ProviderInvoice(long Id, string AgreementId, string? Reference, decimal Price,
    string Currency, DateTimeOffset DebitDate, long? PaymentId);

public sealed record ProviderPayment(long Id, long? PayerId, string Status, decimal Price, string Currency,
    DateTimeOffset? DateApproved, bool? LiveMode, DateTimeOffset? LastUpdated = null, decimal? RefundedAmount = null,
    bool MatchesSandboxAccounts = false);

public interface ISubscriptionCancellationGateway
{
    Task<ProviderAgreement> CancelAsync(string id, CancellationToken ct);
}
