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
        => plan.Benefits.OrderBy(benefit => benefit.Key, StringComparer.Ordinal)
            .Select(benefit => new PlanBenefitDto(benefit.Key, benefit.Value, benefit.Value > 0 && (benefit.Key switch
            {
                PlanBenefit.RecommendationsPerDay => recommendations.Value.Enabled,
                PlanBenefit.ActivityComparison => plan.Code == SubscriptionPlanCode.Premium,
                _ => false,
            }))).ToArray();
}
