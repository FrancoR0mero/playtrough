namespace Playtrough.Api.Models;

public enum SubscriptionPlanCode { Free, Premium }
public enum SubscriptionInterval { Month }

public sealed class SubscriptionPlan
{
    public int Id { get; init; }
    public SubscriptionPlanCode Code { get; init; }
    public int Version { get; init; }
    public decimal? Price { get; init; }
    public required string Currency { get; init; }
    public SubscriptionInterval? Interval { get; init; }
    public bool IsActive { get; init; }
    public ICollection<PlanBenefit> Benefits { get; } = new List<PlanBenefit>();
}

public sealed class PlanBenefit
{
    internal const string RecommendationsPerDay = "recommendationsPerDay";
    internal const string RecommendationsUnlimited = "recommendationsUnlimited";
    internal const string ActivityComparison = "activityComparison";
    internal const string PremiumAppearance = "premiumAppearance";

    public int PlanId { get; init; }
    public required string Key { get; init; }
    public int Value { get; init; }
}
