using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Playtrough.Api.Subscriptions;

namespace Playtrough.Api.Services.Implementations;

public sealed class AccountSubscriptions(AppDbContext db, EntitlementService entitlements, IOptions<SubscriptionCheckoutOptions> options,
    SubscriptionCatalog catalog)
{
    internal async Task<AccountSubscriptionDto> MineAsync(int userId, CancellationToken ct)
    {
        var access = await entitlements.ResolveAsync(userId, ct);
        var item = access.Subscription;
        if (item is null) return new("none", access.PlanCode, null, null, null, access.Benefits);

        var now = access.Now;
        var accessEndsAt = access.AccessEndsAt;
        var status = item.Status switch
        {
            UserSubscriptionStatus.Active when item.PaidThrough is null => UserSubscriptionStatus.Pending,
            _ when accessEndsAt is { } end && end <= now => UserSubscriptionStatus.Expired,
            _ => item.Status,
        };
        var plan = catalog.Describe(item.Plan);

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
        return new(JsonNamingPolicy.CamelCase.ConvertName(status.ToString()), access.PlanCode,
            plan, renewal, accessEndsAt, access.Benefits, canResume, canCancel, cancellationStatus);
    }
}
