using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

internal sealed class PaymentConfirmation(AppDbContext db, TimeProvider clock, IOptions<SubscriptionCheckoutOptions> options,
    SubscriptionCancellation cancellation)
{
    private const string Provider = MercadoPagoSubscriptionGateway.Provider;

    internal async Task<long?> AttachAgreementAsync(ProviderAgreement agreement, CancellationToken ct)
    {
        if (!Guid.TryParseExact(agreement.Reference, "N", out var key)) return null;
        var operation = await db.SubscriptionOperations.AsNoTracking()
            .Include(item => item.Subscription).ThenInclude(item => item.Plan)
            .SingleOrDefaultAsync(item => item.Id == key, ct);
        if (operation is null || operation.Status == SubscriptionOperationStatus.Rejected) return null;
        var subscription = operation.Subscription;
        if (subscription.Provider != Provider || subscription.UserId != operation.UserId
            || subscription.Plan.Code != SubscriptionPlanCode.Premium || subscription.Plan.Interval != SubscriptionInterval.Month
            || subscription.Plan.Price != agreement.Price || subscription.Plan.Currency != agreement.Currency) return null;

        var target = db.UserSubscriptions.Where(item => item.Id == subscription.Id
            && (item.ExternalSubscriptionId == null || item.ExternalSubscriptionId == agreement.Id));
        var nextPayment = agreement.Status == "authorized" ? agreement.NextPaymentDate?.UtcDateTime : null;
        await target.Where(item => item.CancellationStatus != SubscriptionCancellationStatus.Confirmed
                && (item.ExternalVersion == null || item.ExternalVersion <= agreement.Version))
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ExternalSubscriptionId, agreement.Id)
                .SetProperty(item => item.ExternalStatus, agreement.Status).SetProperty(item => item.ExternalVersion, agreement.Version)
                .SetProperty(item => item.NextRenewalAt, nextPayment), ct);
        if (!await target.AnyAsync(ct)) return null;
        if (SubscriptionCancellation.IsCanceled(agreement.Status)) await cancellation.ConfirmAsync(subscription.Id, agreement, ct);
        return subscription.Id;
    }

    internal async Task RecordAsync(long subscriptionId, ProviderAgreement agreement, ProviderInvoice invoice,
        ProviderPayment payment, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var state = payment.Status == "approved" && payment.RefundedAmount >= payment.Price ? "refunded" : payment.Status;
        var approvedAt = payment.DateApproved?.UtcDateTime;
        if (invoice.AgreementId != agreement.Id || (invoice.Reference is not null && invoice.Reference != agreement.Reference)
            || invoice.PaymentId != payment.Id || agreement.PayerId is not > 0 || payment.PayerId != agreement.PayerId
            || state is not ("approved" or "rejected" or "refunded" or "charged_back")
            || payment.LiveMode == true && !payment.MatchesSandboxAccounts
            || state == "approved" && approvedAt is null || approvedAt > now.AddMinutes(5)
            || invoice.Price != agreement.Price || payment.Price != agreement.Price
            || invoice.Currency != agreement.Currency || payment.Currency != agreement.Currency
            || invoice.DebitDate.Year >= 9999) return;

        await using var transaction = await SubscriptionTransactions.BeginAsync(db, ct);
        var subscriptions = db.UserSubscriptions.Where(item => item.Id == subscriptionId && item.ExternalSubscriptionId == agreement.Id);
        await subscriptions.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status), ct);
        var subscription = await subscriptions.AsNoTracking().SingleOrDefaultAsync(ct);
        if (subscription is null) return;

        var paymentId = payment.Id.ToString(CultureInfo.InvariantCulture);
        var invoiceId = invoice.Id.ToString(CultureInfo.InvariantCulture);
        PaymentRecord? recorded = null;
        SubscriptionStateHistory? history = null;
        SubscriptionPaymentRefund? refund = null;
        OutboxMessage? notice = null;
        try
        {
            var previous = await db.PaymentRecords.AsNoTracking().SingleOrDefaultAsync(item => item.Provider == Provider
                && item.ExternalPaymentId == paymentId, ct);
            var updatedAt = payment.LastUpdated?.UtcDateTime ?? approvedAt;
            var changed = previous?.Status != state;
            if (previous is not null && (previous.SubscriptionId != subscriptionId || previous.ExternalInvoiceId != invoiceId
                || previous.ProviderUpdatedAt > updatedAt
                || (previous.Status is "refunded" or "charged_back") && (state is "approved" or "rejected")
                || previous.Status == "approved" && state == "rejected")) return;
            var refunded = state switch
            {
                "refunded" or "charged_back" => payment.Price,
                "approved" => Math.Clamp(payment.RefundedAmount ?? 0m, 0m, payment.Price),
                _ => 0m,
            };
            var alreadyRefunded = previous?.RefundedAmount ?? 0m;
            var refundTotal = Math.Max(alreadyRefunded, refunded);
            if (previous is null)
            {
                recorded = new PaymentRecord
                {
                    SubscriptionId = subscriptionId, Provider = Provider, ExternalPaymentId = paymentId, ExternalInvoiceId = invoiceId,
                    Status = state, Amount = payment.Price, RefundedAmount = refundTotal, Currency = payment.Currency,
                    ApprovedAt = approvedAt, ProviderUpdatedAt = updatedAt,
                    PeriodStart = invoice.DebitDate.UtcDateTime, PeriodEnd = invoice.DebitDate.AddMonths(1).UtcDateTime,
                };
                db.PaymentRecords.Add(recorded);
                await db.SaveChangesAsync(ct);
            }
            else if (changed || refundTotal > alreadyRefunded
                || approvedAt.HasValue && !previous.ApprovedAt.HasValue
                || updatedAt is not null && (previous.ProviderUpdatedAt is null || updatedAt > previous.ProviderUpdatedAt))
            {
                await db.PaymentRecords.Where(item => item.Id == previous.Id).ExecuteUpdateAsync(set => set
                    .SetProperty(item => item.Status, state).SetProperty(item => item.ApprovedAt, item => item.ApprovedAt ?? approvedAt)
                    .SetProperty(item => item.RefundedAmount, refundTotal)
                    .SetProperty(item => item.ProviderUpdatedAt, item => updatedAt ?? item.ProviderUpdatedAt), ct);
            }

            var period = recorded ?? previous!;
            if (refundTotal > alreadyRefunded)
            {
                refund = new SubscriptionPaymentRefund { PaymentRecordId = period.Id, Amount = refundTotal - alreadyRefunded, RecordedAt = now };
                db.SubscriptionPaymentRefunds.Add(refund);
            }
            var transition = state switch
            {
                "approved" => await ApprovedAsync(subscription, period, now, ct),
                "rejected" => await RejectedAsync(subscription, period, now, ct),
                _ when changed => await ReverseAsync(subscription, period, now, ct),
                _ => null,
            };
            if (transition is not null)
            {
                await subscriptions.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, transition.Status)
                    .SetProperty(item => item.CurrentPeriodStart, transition.Start).SetProperty(item => item.PaidThrough, transition.End)
                    .SetProperty(item => item.GraceUntil, transition.Grace)
                    .SetProperty(item => item.CheckoutOwnerId, transition.Status == UserSubscriptionStatus.Canceled
                        && (transition.End == null || transition.End <= now) ? null : subscription.CheckoutOwnerId), ct);
                history = new SubscriptionStateHistory
                {
                    SubscriptionId = subscriptionId, Reason = transition.Reason, PreviousStatus = subscription.Status,
                    Status = transition.Status, PaidThrough = transition.End, GraceUntil = transition.Grace, RecordedAt = now,
                };
                db.SubscriptionStateHistory.Add(history);
                notice = transition.Reason switch
                {
                    "activation" => OutboxEvents.Enqueue(db, subscriptionId, new SubscriptionActivated(subscription.UserId), now),
                    "payment_failure" => OutboxEvents.Enqueue(db, subscriptionId, new PaymentFailed(subscription.UserId), now),
                    "payment_reversal" when subscription.AccessEndsAt() > now && (transition.End == null || transition.End <= now)
                        => OutboxEvents.Enqueue(db, subscriptionId, new SubscriptionExpired(subscription.UserId), now),
                    _ => null,
                };
            }
            if (history is not null || refund is not null) await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        finally
        {
            if (recorded is not null) db.Entry(recorded).State = EntityState.Detached;
            if (history is not null) db.Entry(history).State = EntityState.Detached;
            if (refund is not null) db.Entry(refund).State = EntityState.Detached;
            if (notice is not null) db.Entry(notice).State = EntityState.Detached;
        }
    }

    private async Task<Transition?> ApprovedAsync(UserSubscription subscription, PaymentRecord period, DateTime now, CancellationToken ct)
    {
        if (period.PeriodStart > now || subscription.PaidThrough >= period.PeriodEnd) return null;
        var canceled = subscription.CancellationStatus == SubscriptionCancellationStatus.Confirmed
            || subscription.Status == UserSubscriptionStatus.Canceled;
        var status = canceled && period.PeriodEnd > now ? UserSubscriptionStatus.Canceled : subscription.Status;
        var active = period.PeriodEnd > now && !canceled;
        if (active) status = UserSubscriptionStatus.Active;
        else if (status == UserSubscriptionStatus.Pending) status = UserSubscriptionStatus.Expired;
        var activated = active && !await db.SubscriptionStateHistory.AnyAsync(item => item.SubscriptionId == subscription.Id
            && item.Reason == "activation", ct);
        return new(status, period.PeriodStart, period.PeriodEnd, active ? null : subscription.GraceUntil, activated ? "activation" : "paid_period");
    }

    private async Task<Transition?> RejectedAsync(UserSubscription subscription, PaymentRecord period, DateTime now, CancellationToken ct)
    {
        if (period.PeriodStart > now || subscription.Status is UserSubscriptionStatus.Canceled or UserSubscriptionStatus.PastDue
            or UserSubscriptionStatus.Expired
            || await db.PaymentRecords.AnyAsync(item => item.SubscriptionId == subscription.Id && item.Status == "approved"
                && item.PeriodStart >= period.PeriodStart && item.PeriodStart <= now, ct)) return null;
        var grace = options.Value.GraceDays > 0 ? subscription.PaidThrough?.AddDays(options.Value.GraceDays) : null;
        return new(UserSubscriptionStatus.PastDue, subscription.CurrentPeriodStart, subscription.PaidThrough, grace, "payment_failure");
    }

    private async Task<Transition?> ReverseAsync(UserSubscription subscription, PaymentRecord period, DateTime now, CancellationToken ct)
    {
        if (subscription.CurrentPeriodStart != period.PeriodStart || subscription.PaidThrough != period.PeriodEnd) return null;
        var previous = await db.PaymentRecords.AsNoTracking().Where(item => item.SubscriptionId == subscription.Id
                && item.Status == "approved" && item.PeriodStart <= now)
            .OrderByDescending(item => item.PeriodEnd).ThenBy(item => item.Id).FirstOrDefaultAsync(ct);
        var status = subscription.Status == UserSubscriptionStatus.Canceled ? UserSubscriptionStatus.Canceled
            : previous?.PeriodEnd > now ? UserSubscriptionStatus.Active : UserSubscriptionStatus.Expired;
        return new(status, previous?.PeriodStart, previous?.PeriodEnd, null, "payment_reversal");
    }

    private sealed record Transition(UserSubscriptionStatus Status, DateTime? Start, DateTime? End, DateTime? Grace, string Reason);
}
