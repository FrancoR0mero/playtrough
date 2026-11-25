namespace Playtrough.Api.Dtos.Subscriptions;

public sealed record AccountSubscriptionDto(string Status, string EffectivePlan, SubscriptionPlanDto? Plan,
    DateTime? NextRenewalAt, DateTime? AccessEndsAt, bool CanResumeCheckout = false);
