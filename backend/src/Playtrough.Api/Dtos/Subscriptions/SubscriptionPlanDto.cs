namespace Playtrough.Api.Dtos.Subscriptions;

public sealed record SubscriptionPlanDto(string Code, int Version, decimal? Price, string Currency,
    string? Interval, IReadOnlyList<PlanBenefitDto> Benefits, bool CanStartCheckout = false);

public sealed record PlanBenefitDto(string Key, int Value, bool IsAvailable);
