using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Subscriptions;

public sealed class SubscriptionCancellation(AppDbContext db, IOptions<SubscriptionCheckoutOptions> options, TimeProvider clock,
    ISubscriptionConfirmationGateway confirmation, ISubscriptionCancellationGateway gateway)
{
    internal async Task<string> RequestAsync(int userId, CancellationToken ct)
    {
        if (!options.Value.Enabled) return "disabled";
        var subscription = await db.UserSubscriptions.AsNoTracking().Where(item => item.UserId == userId)
            .OrderByDescending(item => item.Id).FirstOrDefaultAsync(ct);
        if (subscription is null || subscription.Provider != MercadoPagoSubscriptionGateway.Provider) return "unavailable";
        if (subscription.CancellationStatus == SubscriptionCancellationStatus.Confirmed) return "confirmed";
        if (subscription.CheckoutOwnerId != userId || subscription.ExternalSubscriptionId is null) return "unavailable";
        return await AttemptAsync(subscription.Id, requested: true, ct);
    }

    internal async Task ReconcileDueAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return;
        var now = Now();
        var due = await db.UserSubscriptions.Where(item =>
            (item.CancellationStatus == SubscriptionCancellationStatus.Pending
                || item.CancellationStatus == SubscriptionCancellationStatus.Rejected
                && db.Users.Any(user => user.Id == item.UserId && user.ClosedAt != null))
            && (item.CancellationRetryAt == null || item.CancellationRetryAt <= now))
            .OrderBy(item => item.CancellationRetryAt).ThenBy(item => item.Id)
            .Select(item => new { item.Id, item.CancellationStatus }).Take(20).ToArrayAsync(ct);
        foreach (var item in due)
            await AttemptAsync(item.Id, requested: item.CancellationStatus == SubscriptionCancellationStatus.Rejected, ct);
    }

    private async Task<string> AttemptAsync(long id, bool requested, CancellationToken ct)
    {
        var now = Now();
        var lease = Guid.NewGuid();
        var leaseUntil = now.AddMinutes(2);
        var target = db.UserSubscriptions.Where(item => item.Id == id);
        var changed = await target.Where(item =>
                item.CancellationStatus == SubscriptionCancellationStatus.Pending
                    && (item.CancellationRetryAt == null || item.CancellationRetryAt <= now)
                || requested && (item.CancellationStatus == null || item.CancellationStatus == SubscriptionCancellationStatus.Rejected))
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.CancellationStatus, SubscriptionCancellationStatus.Pending)
                .SetProperty(item => item.CancellationLeaseId, lease).SetProperty(item => item.CancellationRetryAt, leaseUntil), ct);
        if (changed == 0)
        {
            var status = await target.Select(item => item.CancellationStatus).SingleAsync(ct);
            return status == SubscriptionCancellationStatus.Confirmed ? "confirmed" : "pending";
        }

        var operation = await db.SubscriptionOperations.AsNoTracking().Include(item => item.Subscription).ThenInclude(item => item.Plan)
            .SingleOrDefaultAsync(item => item.SubscriptionId == id, ct);
        var subscription = operation?.Subscription;
        var rejected = false;
        try
        {
            if (operation is not null && subscription?.ExternalSubscriptionId is { } externalId)
            {
                // Look up the canonical state before retrying a request whose response may have been lost.
                var agreement = await confirmation.GetAgreementAsync(externalId, ct);
                if (Matches(operation, agreement, externalId))
                {
                    if (!IsCanceled(agreement.Status)) agreement = await gateway.CancelAsync(externalId, ct);
                    if (Matches(operation, agreement, externalId) && IsCanceled(agreement.Status)
                        && await ConfirmAsync(id, agreement, ct)) return "confirmed";
                }
            }
        }
        catch (SubscriptionGatewayException error) { rejected = error.Rejected; }

        var closedAccount = rejected && await target.AnyAsync(item =>
            db.Users.Any(user => user.Id == item.UserId && user.ClosedAt != null), ct);
        var statusToSave = rejected && !closedAccount ? SubscriptionCancellationStatus.Rejected : SubscriptionCancellationStatus.Pending;
        var retryAt = closedAccount ? Now().AddHours(1) : rejected ? (DateTime?)null : Now().AddSeconds(30);
        var saved = await target.Where(item => item.CancellationLeaseId == lease).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.CancellationStatus, statusToSave).SetProperty(item => item.CancellationRetryAt, retryAt)
            .SetProperty(item => item.CancellationLeaseId, (Guid?)null), ct);
        if (saved == 0 && await target.AnyAsync(item => item.CancellationStatus == SubscriptionCancellationStatus.Confirmed, ct))
            return "confirmed";
        return rejected ? "rejected" : "pending";
    }

    internal async Task<bool> ConfirmAsync(long id, ProviderAgreement agreement, CancellationToken ct)
    {
        var now = Now();
        var target = db.UserSubscriptions.Where(item => item.Id == id && item.ExternalSubscriptionId == agreement.Id);
        await using var transaction = await SubscriptionTransactions.BeginAsync(db, ct);
        await target.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status), ct);
        var current = await target.AsNoTracking().SingleOrDefaultAsync(ct);
        if (current is null || current.ExternalVersion > agreement.Version) return false;
        if (current.CancellationStatus == SubscriptionCancellationStatus.Confirmed) return true;
        await target.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, UserSubscriptionStatus.Canceled)
            .SetProperty(item => item.CancellationStatus, SubscriptionCancellationStatus.Confirmed)
            .SetProperty(item => item.ExternalStatus, agreement.Status).SetProperty(item => item.ExternalVersion, agreement.Version)
            .SetProperty(item => item.NextRenewalAt, (DateTime?)null).SetProperty(item => item.GraceUntil, (DateTime?)null)
            .SetProperty(item => item.CheckoutOwnerId, current.PaidThrough > now ? current.CheckoutOwnerId : null)
            .SetProperty(item => item.CancellationLeaseId, (Guid?)null).SetProperty(item => item.CancellationRetryAt, (DateTime?)null), ct);
        var history = new SubscriptionStateHistory
        {
            SubscriptionId = id, PreviousStatus = current.Status, Status = UserSubscriptionStatus.Canceled,
            Reason = "cancellation", PaidThrough = current.PaidThrough, RecordedAt = now,
        };
        db.SubscriptionStateHistory.Add(history);
        try
        {
            await db.SaveChangesAsync(ct);
            if (await db.Users.AnyAsync(user => user.Id == current.UserId && user.ClosureContact != null, ct)
                && !await db.UserSubscriptions.AnyAsync(item => item.UserId == current.UserId
                    && item.CancellationStatus == SubscriptionCancellationStatus.Pending, ct))
                await OutboxEvents.SaveAsync(db, current.UserId, new AccountClosurePremiumCanceled(current.UserId), now, ct);
            await transaction.CommitAsync(ct);
        }
        finally { db.Entry(history).State = EntityState.Detached; }
        return true;
    }

    private static bool Matches(SubscriptionOperation operation, ProviderAgreement agreement, string id)
        => agreement.Id == id && agreement.Reference == operation.Id.ToString("N")
            && agreement.Price == operation.Subscription.Plan.Price && agreement.Currency == operation.Subscription.Plan.Currency;

    internal static bool IsCanceled(string status) => status is "canceled" or "cancelled";
    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
