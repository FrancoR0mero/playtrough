namespace Playtrough.Api.Models;

public sealed class PaymentWebhookReceipt
{
    public long Id { get; set; }
    public required string Topic { get; init; }
    public required string EventId { get; init; }
    public required string ResourceId { get; init; }
    public DateTime ReceivedAt { get; init; }
}

public sealed class PaymentRecord
{
    public long Id { get; set; }
    public long SubscriptionId { get; init; }
    public required string Provider { get; init; }
    public required string ExternalPaymentId { get; init; }
    public required string ExternalInvoiceId { get; init; }
    public required string Status { get; set; }
    public decimal Amount { get; init; }
    public decimal RefundedAmount { get; set; }
    public required string Currency { get; init; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? ProviderUpdatedAt { get; set; }
    public DateTime PeriodStart { get; init; }
    public DateTime PeriodEnd { get; init; }
}

public sealed class SubscriptionPaymentRefund
{
    public long Id { get; set; }
    public long PaymentRecordId { get; init; }
    public PaymentRecord Payment { get; init; } = null!;
    public decimal Amount { get; init; }
    public DateTime RecordedAt { get; init; }
}

public sealed class SubscriptionStateHistory
{
    public long Id { get; set; }
    public long SubscriptionId { get; init; }
    public required string Reason { get; init; }
    public UserSubscriptionStatus PreviousStatus { get; init; }
    public UserSubscriptionStatus Status { get; init; }
    public DateTime? PaidThrough { get; init; }
    public DateTime? GraceUntil { get; init; }
    public DateTime RecordedAt { get; init; }
}
