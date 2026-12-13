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
        var effectivePlan = subscription is not null && HasAccess(subscription.Status, subscription.CurrentPeriodStart, endsAt, now)
            ? subscription.Plan
            : await SubscriptionCatalog.CurrentPlans(db).Where(plan => plan.Code == SubscriptionPlanCode.Free)
                .Include(plan => plan.Benefits).SingleOrDefaultAsync(ct);
        return new(subscription, now, endsAt, effectivePlan,
            effectivePlan is null ? [] : catalog.DescribeBenefits(effectivePlan));
    }

    internal static async Task<Dictionary<int, string>> ReadPremiumThemesAsync(AppDbContext db, TimeProvider clock,
        IEnumerable<int> authorIds, CancellationToken ct)
    {
        var ids = authorIds.Distinct().ToArray();
        if (ids.Length == 0) return [];

        var rows = await (from item in LatestPremiumSubscriptions(db)
                          join author in db.Users.AsNoTracking() on item.UserId equals author.Id
                          where ids.Contains(item.UserId) && author.ClosedAt == null
                          select new { item.UserId, author.PremiumTheme, item.Status, item.CurrentPeriodStart,
                              item.PaidThrough, item.GraceUntil }).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        return rows.Where(row => HasAccess(row.Status, row.CurrentPeriodStart,
                UserSubscription.AccessEndsAt(row.Status, row.PaidThrough, row.GraceUntil), now))
            .ToDictionary(row => row.UserId, row => row.PremiumTheme ?? PremiumThemes.Classic);
    }

    internal static async Task<string?> ReadPremiumThemeAsync(AppDbContext db, TimeProvider clock, int authorId, CancellationToken ct)
        => (await ReadPremiumThemesAsync(db, clock, [authorId], ct)).GetValueOrDefault(authorId);

    // A newer subscription supersedes an older one even if the new one is pending.
    internal static IQueryable<UserSubscription> LatestPremiumSubscriptions(AppDbContext db)
        => db.UserSubscriptions.AsNoTracking().Where(item => item.Plan.Code == SubscriptionPlanCode.Premium
            && !db.UserSubscriptions.Any(newer => newer.UserId == item.UserId && newer.Id > item.Id));

    internal static string? VisiblePremiumTheme(string? theme, UserSubscriptionStatus? status, DateTime? start,
        DateTime? paidThrough, DateTime? graceUntil, DateTime now)
        => status is { } state && HasAccess(state, start, UserSubscription.AccessEndsAt(state, paidThrough, graceUntil), now)
            ? theme ?? PremiumThemes.Classic : null;

    private static bool HasAccess(UserSubscriptionStatus status, DateTime? start, DateTime? end, DateTime now)
        => status != UserSubscriptionStatus.Expired && (start is null || start <= now) && end > now;
}
