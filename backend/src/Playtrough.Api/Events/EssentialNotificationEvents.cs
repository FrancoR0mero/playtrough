namespace Playtrough.Api.Events;

internal interface IEssentialNotificationEvent : IDomainEvent
{
    int RecipientId { get; }
}

internal sealed record ModerationDecisionApplied(int RecipientId) : IEssentialNotificationEvent;
internal sealed record AccountSuspensionIssued(int RecipientId) : IEssentialNotificationEvent;
internal sealed record ModerationWarningIssued(int RecipientId) : IEssentialNotificationEvent;
internal sealed record ModerationContentRestored(int RecipientId) : IEssentialNotificationEvent;
internal sealed record ModerationCaseDismissed(long CaseId, long LastReportId) : IDomainEvent;
internal sealed record ModerationAppealResolved(int RecipientId) : IEssentialNotificationEvent;
internal sealed record SubscriptionActivated(int RecipientId) : IEssentialNotificationEvent;
internal sealed record PaymentFailed(int RecipientId) : IEssentialNotificationEvent;
internal sealed record SubscriptionExpired(int RecipientId) : IEssentialNotificationEvent;
