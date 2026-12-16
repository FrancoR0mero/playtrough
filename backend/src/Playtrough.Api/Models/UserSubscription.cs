namespace Playtrough.Api.Models;

public enum UserSubscriptionStatus { Pending, Active, PastDue, Canceled, Expired }
public enum SubscriptionCancellationStatus { Pending, Confirmed, Rejected }

public sealed class UserSubscription
{
    public long Id { get; init; }
    public int UserId { get; init; }
    public int PlanId { get; init; }
    public SubscriptionPlan Plan { get; init; } = null!;
    public int? CheckoutOwnerId { get; init; }
    public string? Provider { get; init; }
    public string? ExternalSubscriptionId { get; set; }
    public string? ExternalStatus { get; set; }
    public long? ExternalVersion { get; set; }
    public DateTime? CurrentPeriodStart { get; set; }
    public DateTime? NextReconcileAt { get; set; }
    public SubscriptionCancellationStatus? CancellationStatus { get; set; }
    public Guid? CancellationLeaseId { get; set; }
    public DateTime? CancellationRetryAt { get; set; }
    public UserSubscriptionStatus Status { get; set; }
    public DateTime? PaidThrough { get; set; }
    public DateTime? GraceUntil { get; set; }
    public DateTime? NextRenewalAt { get; set; }

    internal DateTime? AccessEndsAt()
        => AccessEndsAt(Status, PaidThrough, GraceUntil);

    internal static DateTime? AccessEndsAt(UserSubscriptionStatus status, DateTime? paidThrough, DateTime? graceUntil)
        => status switch
        {
            UserSubscriptionStatus.Active or UserSubscriptionStatus.Canceled => paidThrough,
            UserSubscriptionStatus.PastDue or UserSubscriptionStatus.Expired when paidThrough.HasValue =>
                graceUntil > paidThrough ? graceUntil : paidThrough,
            _ => null,
        };
}
