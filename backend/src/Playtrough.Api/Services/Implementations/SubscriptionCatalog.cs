using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Playtrough.Api.Recommendations;
using Playtrough.Api.Subscriptions;

namespace Playtrough.Api.Services.Implementations;

public sealed class SubscriptionCatalog(AppDbContext db, IOptions<SubscriptionCheckoutOptions> options,
    IOptions<RecommendationOptions> recommendations)
{
    private const int FreeDailyRecommendations = 5;

    public async Task<IReadOnlyList<SubscriptionPlanDto>> ListAsync(CancellationToken ct)
    {
        var plans = await CurrentPlans(db)
            .OrderBy(plan => plan.Code)
            .Include(plan => plan.Benefits)
            .ToArrayAsync(ct);

        return plans.Select(plan => Describe(plan) with
        {
            CanStartCheckout = options.Value.Enabled && plan.Code == SubscriptionPlanCode.Premium
                && plan.Price > 0 && plan.Currency == "ARS" && plan.Interval == SubscriptionInterval.Month,
        }).ToArray();
    }

    internal static IQueryable<SubscriptionPlan> CurrentPlans(AppDbContext db)
        => db.SubscriptionPlans.AsNoTracking().Where(plan => plan.IsActive
            && !db.SubscriptionPlans.Any(newer => newer.Code == plan.Code && newer.Version > plan.Version));

    internal SubscriptionPlanDto Describe(SubscriptionPlan plan)
        => new(plan.Code.ToString().ToLowerInvariant(), plan.Version,
            plan.Price, plan.Currency, plan.Interval?.ToString().ToLowerInvariant(), DescribeBenefits(plan));

    internal IReadOnlyList<PlanBenefitDto> DescribeBenefits(SubscriptionPlan plan)
    {
        var premium = plan.Code == SubscriptionPlanCode.Premium;
        // The recommendation policy applies to every version of the effective plan.
        var recommendation = premium
            ? new PlanBenefitDto(PlanBenefit.RecommendationsUnlimited, 1, recommendations.Value.Enabled)
            : new PlanBenefitDto(PlanBenefit.RecommendationsPerDay, FreeDailyRecommendations, recommendations.Value.Enabled);
        var benefits = plan.Benefits.Where(benefit => benefit.Key is not
                (PlanBenefit.RecommendationsPerDay or PlanBenefit.RecommendationsUnlimited or PlanBenefit.PremiumAppearance))
            .Select(benefit => new PlanBenefitDto(benefit.Key, benefit.Value,
                benefit.Value > 0 && benefit.Key == PlanBenefit.ActivityComparison && premium))
            .Append(recommendation);
        if (premium) benefits = benefits.Append(new PlanBenefitDto(PlanBenefit.PremiumAppearance, 1, true));
        return benefits.OrderBy(benefit => benefit.Key, StringComparer.Ordinal).ToArray();
    }
}
