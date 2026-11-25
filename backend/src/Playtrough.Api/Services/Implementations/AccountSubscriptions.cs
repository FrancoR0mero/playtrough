using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class AccountSubscriptions(AppDbContext db, TimeProvider clock)
{
    internal async Task<AccountSubscriptionDto> MineAsync(int userId, CancellationToken ct)
    {
        var item = await db.UserSubscriptions.AsNoTracking().Where(item => item.UserId == userId)
            .OrderByDescending(item => item.Id).Include(item => item.Plan).ThenInclude(plan => plan.Benefits)
            .FirstOrDefaultAsync(ct);
        if (item is null) return new("none", "free", null, null, null);

        var now = clock.GetUtcNow().UtcDateTime;
        var accessEndsAt = item.AccessEndsAt();
        var status = item.Status switch
        {
            UserSubscriptionStatus.Active when item.PaidThrough is null => UserSubscriptionStatus.Pending,
            _ when accessEndsAt is { } end && end <= now => UserSubscriptionStatus.Expired,
            _ => item.Status,
        };
        var hasAccess = status is not UserSubscriptionStatus.Expired && accessEndsAt is { } until && until > now;
        var plan = SubscriptionCatalog.Describe(item.Plan);

        var renewal = status == UserSubscriptionStatus.Active && item.NextRenewalAt > now ? item.NextRenewalAt : null;
        return new(JsonNamingPolicy.CamelCase.ConvertName(status.ToString()), hasAccess ? plan.Code : "free",
            plan, renewal, accessEndsAt);
    }
}
