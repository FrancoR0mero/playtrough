using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class EntitlementService(AppDbContext db, TimeProvider clock, SubscriptionCatalog catalog)
{
    internal sealed record Access(UserSubscription? Subscription, DateTime Now, DateTime? AccessEndsAt,
        SubscriptionPlan? EffectivePlan, IReadOnlyList<PlanBenefitDto> Benefits)
    {
        internal string PlanCode => EffectivePlan?.Code.ToString().ToLowerInvariant() ?? "free";
        internal bool HasPremiumAppearance => Benefits.Any(benefit => benefit.Key == PlanBenefit.PremiumAppearance && benefit.IsAvailable);

        internal string? VisiblePremiumTheme(string? theme) => HasPremiumAppearance ? theme ?? PremiumThemes.Classic : null;
    }

    internal async Task<Access> ResolveAsync(int userId, CancellationToken ct)
    {
        var subscription = await db.UserSubscriptions.AsNoTracking().Where(item => item.UserId == userId)
            .OrderByDescending(item => item.Id).Include(item => item.Plan).ThenInclude(plan => plan.Benefits)
            .FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var endsAt = subscription?.AccessEndsAt();
        var effectivePlan = subscription is { Status: not UserSubscriptionStatus.Expired } &&
            (subscription.CurrentPeriodStart is null || subscription.CurrentPeriodStart <= now) && endsAt > now
            ? subscription.Plan
            : await SubscriptionCatalog.CurrentPlans(db).Where(plan => plan.Code == SubscriptionPlanCode.Free)
                .Include(plan => plan.Benefits).SingleOrDefaultAsync(ct);
        return new(subscription, now, endsAt, effectivePlan,
            effectivePlan is null ? [] : catalog.DescribeBenefits(effectivePlan));
    }
}
