namespace Playtrough.Api.Dtos.Subscriptions;

public sealed record AccountSubscriptionDto(string Status, string EffectivePlan, SubscriptionPlanDto? Plan,
    DateTime? NextRenewalAt, DateTime? AccessEndsAt, IReadOnlyList<PlanBenefitDto> Benefits,
    bool CanResumeCheckout = false, bool CanCancel = false, string? CancellationStatus = null);

public sealed record SubscriptionCancellationDto(string Status);
