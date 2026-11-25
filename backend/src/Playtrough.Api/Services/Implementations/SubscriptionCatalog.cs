using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class SubscriptionCatalog(AppDbContext db)
{
    public async Task<IReadOnlyList<SubscriptionPlanDto>> ListAsync(CancellationToken ct)
    {
        var plans = await db.SubscriptionPlans.AsNoTracking()
            .Where(plan => plan.IsActive && !db.SubscriptionPlans.Any(newer => newer.Code == plan.Code && newer.Version > plan.Version))
            .OrderBy(plan => plan.Code)
            .Include(plan => plan.Benefits)
            .ToArrayAsync(ct);

        return plans.Select(Describe).ToArray();
    }

    internal static SubscriptionPlanDto Describe(SubscriptionPlan plan)
        => new(plan.Code.ToString().ToLowerInvariant(), plan.Version,
            plan.Price, plan.Currency, plan.Interval?.ToString().ToLowerInvariant(),
            // The catalog stores quotas ahead of their rollout. Expose availability explicitly for clients.
            plan.Benefits.OrderBy(benefit => benefit.Key, StringComparer.Ordinal)
                .Select(benefit => new PlanBenefitDto(benefit.Key, benefit.Value, IsAvailable: false)).ToArray());
}
