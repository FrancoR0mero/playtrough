namespace Playtrough.Api.Models;

public enum SubscriptionOperationStatus { Pending, Uncertain, Ready, Rejected }

public sealed class SubscriptionOperation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public long SubscriptionId { get; init; }
    public UserSubscription Subscription { get; init; } = null!;
    public int UserId { get; init; }
    public Guid IdempotencyKey { get; init; }
    public required string PayerEmail { get; init; }
    public SubscriptionOperationStatus Status { get; set; }
    public DateTime CreatedAt { get; init; }
    public Guid? LeaseId { get; set; }
    public DateTime? RetryAfter { get; set; }
    public string? CheckoutUrl { get; set; }
}
