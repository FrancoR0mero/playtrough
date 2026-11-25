using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

internal sealed class PaymentConfirmation(AppDbContext db, TimeProvider clock)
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
        await target.Where(item => item.ExternalVersion == null || item.ExternalVersion <= agreement.Version)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ExternalSubscriptionId, agreement.Id)
                .SetProperty(item => item.ExternalStatus, agreement.Status).SetProperty(item => item.ExternalVersion, agreement.Version)
                .SetProperty(item => item.NextRenewalAt, nextPayment), ct);
        return await target.AnyAsync(ct) ? subscription.Id : null;
    }

    internal async Task RecordAsync(long subscriptionId, ProviderAgreement agreement, ProviderInvoice invoice,
        ProviderPayment payment, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (invoice.AgreementId != agreement.Id || (invoice.Reference is not null && invoice.Reference != agreement.Reference)
            || invoice.PaymentId != payment.Id || agreement.PayerId is not > 0 || payment.PayerId != agreement.PayerId
            || payment.Status != "approved" || payment.LiveMode == true || payment.DateApproved is not { } approved
            || approved.UtcDateTime > now.AddMinutes(5) || invoice.Price != agreement.Price || payment.Price != agreement.Price
            || invoice.Currency != agreement.Currency || payment.Currency != agreement.Currency
            || invoice.DebitDate.Year >= 9999) return;

        await using var transaction = db.Database.ProviderName == "MySql.EntityFrameworkCore"
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
            : await db.Database.BeginTransactionAsync(ct);
        var subscriptions = db.UserSubscriptions.Where(item => item.Id == subscriptionId && item.ExternalSubscriptionId == agreement.Id);
        await subscriptions.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status), ct);
        var subscription = await subscriptions.AsNoTracking().SingleOrDefaultAsync(ct);
        if (subscription is null) return;

        var paymentId = payment.Id.ToString(CultureInfo.InvariantCulture);
        var invoiceId = invoice.Id.ToString(CultureInfo.InvariantCulture);
        PaymentRecord? recorded = null;
        SubscriptionStateHistory? history = null;
        OutboxMessage? notice = null;
        try
        {
            var previousPayment = await db.PaymentRecords.AsNoTracking().Where(item => item.Provider == Provider &&
                (item.ExternalPaymentId == paymentId || item.ExternalInvoiceId == invoiceId)).ToListAsync(ct);
            if (previousPayment.Any(item => item.SubscriptionId != subscriptionId || item.ExternalPaymentId != paymentId
                || item.ExternalInvoiceId != invoiceId)) return;
            if (previousPayment.Count == 0)
            {
                recorded = new PaymentRecord
                {
                    SubscriptionId = subscriptionId, Provider = Provider, ExternalPaymentId = paymentId, ExternalInvoiceId = invoiceId,
                    Status = "approved", Amount = payment.Price, Currency = payment.Currency, ApprovedAt = approved.UtcDateTime,
                    PeriodStart = invoice.DebitDate.UtcDateTime, PeriodEnd = invoice.DebitDate.AddMonths(1).UtcDateTime,
                };
                db.PaymentRecords.Add(recorded);
                await db.SaveChangesAsync(ct);
            }

            var period = recorded ?? previousPayment[0];
            if (period.Status == "approved" && period.PeriodStart <= now
                && (subscription.PaidThrough is null || period.PeriodEnd > subscription.PaidThrough))
            {
                var status = subscription.Status;
                var active = period.PeriodEnd > now && status != UserSubscriptionStatus.Canceled;
                if (active) status = UserSubscriptionStatus.Active;
                else if (status == UserSubscriptionStatus.Pending) status = UserSubscriptionStatus.Expired;
                var activated = active && !await db.SubscriptionStateHistory.AnyAsync(item =>
                    item.SubscriptionId == subscriptionId && item.Reason == "activation", ct);
                await subscriptions.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, status)
                    .SetProperty(item => item.CurrentPeriodStart, period.PeriodStart).SetProperty(item => item.PaidThrough, period.PeriodEnd)
                    .SetProperty(item => item.GraceUntil, active ? null : subscription.GraceUntil), ct);
                history = new SubscriptionStateHistory
                {
                    SubscriptionId = subscriptionId, Reason = activated ? "activation" : "paid_period", PreviousStatus = subscription.Status,
                    Status = status, PaidThrough = period.PeriodEnd, RecordedAt = now,
                };
                db.SubscriptionStateHistory.Add(history);
                if (activated) notice = OutboxEvents.Enqueue(db, subscriptionId, new SubscriptionActivated(subscription.UserId), now);
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
        finally
        {
            if (recorded is not null) db.Entry(recorded).State = EntityState.Detached;
            if (history is not null) db.Entry(history).State = EntityState.Detached;
            if (notice is not null) db.Entry(notice).State = EntityState.Detached;
        }
    }
}
