using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Playtrough.Api.Subscriptions;

namespace Playtrough.Api.Services.Implementations;

public sealed class AccountSubscriptions(AppDbContext db, TimeProvider clock, IOptions<SubscriptionCheckoutOptions> options)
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
        var canResume = options.Value.Enabled && status == UserSubscriptionStatus.Pending
            && item.CancellationStatus != SubscriptionCancellationStatus.Pending
            && (item.ExternalStatus is null or "pending")
            && await db.SubscriptionOperations.AnyAsync(operation => operation.SubscriptionId == item.Id, ct);
        var canCancel = options.Value.Enabled && item.Provider == MercadoPagoSubscriptionGateway.Provider
            && item.CheckoutOwnerId == userId && item.ExternalSubscriptionId is not null
            && item.CancellationStatus is not (SubscriptionCancellationStatus.Pending or SubscriptionCancellationStatus.Confirmed);
        var cancellationStatus = item.CancellationStatus is { } cancellation
            ? JsonNamingPolicy.CamelCase.ConvertName(cancellation.ToString()) : null;
        return new(JsonNamingPolicy.CamelCase.ConvertName(status.ToString()), hasAccess ? plan.Code : "free",
            plan, renewal, accessEndsAt, canResume, canCancel, cancellationStatus);
    }
}
