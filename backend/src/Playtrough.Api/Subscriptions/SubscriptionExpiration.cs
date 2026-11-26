using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

internal static class SubscriptionTransactions
{
    internal static Task<IDbContextTransaction> BeginAsync(AppDbContext db, CancellationToken ct)
        => db.Database.ProviderName == "MySql.EntityFrameworkCore"
            ? db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
            : db.Database.BeginTransactionAsync(ct);
}

internal sealed class SubscriptionExpiration(AppDbContext db, TimeProvider clock)
{
    internal async Task ExpireDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var due = db.UserSubscriptions.Where(item => item.PaidThrough <= now && (item.Status == UserSubscriptionStatus.Active
            || item.Status == UserSubscriptionStatus.Canceled
            || item.Status == UserSubscriptionStatus.PastDue && (item.GraceUntil == null || item.GraceUntil <= now)));
        var ids = await due.OrderBy(item => item.PaidThrough).ThenBy(item => item.Id).Select(item => item.Id).Take(50).ToArrayAsync(ct);
        foreach (var id in ids)
        {
            await using var transaction = await SubscriptionTransactions.BeginAsync(db, ct);
            var target = due.Where(item => item.Id == id);
            await target.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status), ct);
            var subscription = await target.AsNoTracking().SingleOrDefaultAsync(ct);
            if (subscription is null) continue;
            await target.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, UserSubscriptionStatus.Expired)
                .SetProperty(item => item.CheckoutOwnerId, subscription.Status == UserSubscriptionStatus.Canceled ? null : subscription.CheckoutOwnerId), ct);
            var history = new SubscriptionStateHistory
            {
                SubscriptionId = id, PreviousStatus = subscription.Status, Status = UserSubscriptionStatus.Expired,
                Reason = "expiration", PaidThrough = subscription.PaidThrough, GraceUntil = subscription.GraceUntil, RecordedAt = now,
            };
            db.SubscriptionStateHistory.Add(history);
            var notice = OutboxEvents.Enqueue(db, id, new SubscriptionExpired(subscription.UserId), now);
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            finally
            {
                db.Entry(notice).State = EntityState.Detached;
                db.Entry(history).State = EntityState.Detached;
            }
        }
    }
}
