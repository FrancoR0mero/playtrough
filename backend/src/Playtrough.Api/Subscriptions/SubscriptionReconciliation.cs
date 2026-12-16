using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Subscriptions;

internal sealed class SubscriptionReconciliation(AppDbContext db, ISubscriptionPaymentGateway checkout,
    ISubscriptionConfirmationGateway gateway, PaymentConfirmation confirmation, IOptions<SubscriptionCheckoutOptions> options,
    SubscriptionCancellation cancellation, SubscriptionExpiration expiration, TimeProvider clock,
    ILogger<SubscriptionReconciliation> logger)
{
    internal async Task HandleAsync(PaymentWebhookReceipt receipt, CancellationToken ct)
    {
        if (!options.Value.Enabled) throw new SubscriptionGatewayException();
        if (receipt.Topic == "subscription_preapproval")
        {
            await SyncAsync(receipt.ResourceId, ct);
            return;
        }
        if (!long.TryParse(receipt.ResourceId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return;
        var invoices = receipt.Topic == "subscription_authorized_payment"
            ? new[] { await gateway.GetInvoiceAsync(id, ct) }
            : await gateway.FindInvoicesAsync(null, id, ct);
        foreach (var group in invoices.GroupBy(invoice => invoice.AgreementId))
        {
            var agreement = await gateway.GetAgreementAsync(group.Key, ct);
            await ProcessAsync(agreement, group, ct);
        }
    }

    internal async Task ReconcileDueAsync(CancellationToken ct)
    {
        var contactDeadline = clock.GetUtcNow().UtcDateTime.AddDays(-AccountClosure.ContactRetentionDays);
        await db.Users.Where(user => user.ClosedAt <= contactDeadline && user.ClosureContact != null)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.ClosureContact, (string?)null), ct);
        if (options.Value.Enabled)
        {
            await cancellation.ReconcileDueAsync(ct);
            var now = clock.GetUtcNow();
            if (options.Value.PausePeriodicConfirmationUntil is not { } deadline || deadline <= now)
                await ReconcilePaymentsAsync(now.UtcDateTime, ct);
        }
        await expiration.ExpireDueAsync(ct);
    }

    private async Task ReconcilePaymentsAsync(DateTime now, CancellationToken ct)
    {
        var due = db.UserSubscriptions.AsNoTracking().Where(item => item.Provider == MercadoPagoSubscriptionGateway.Provider
            && item.CheckoutOwnerId != null && (item.Status == UserSubscriptionStatus.Pending
                || item.Status == UserSubscriptionStatus.Active || item.Status == UserSubscriptionStatus.PastDue
                || item.Status == UserSubscriptionStatus.Expired || item.Status == UserSubscriptionStatus.Canceled)
            && (item.NextReconcileAt == null || item.NextReconcileAt <= now));
        var ids = await due.OrderBy(item => item.NextReconcileAt).ThenBy(item => item.Id).Select(item => item.Id).Take(20).ToArrayAsync(ct);
        foreach (var id in ids)
        {
            try
            {
                var operation = await db.SubscriptionOperations.AsNoTracking().Include(item => item.Subscription).ThenInclude(item => item.Plan)
                    .SingleOrDefaultAsync(item => item.SubscriptionId == id, ct);
                var externalId = operation?.Subscription.ExternalSubscriptionId;
                var recentCheckout = externalId is not null && operation is { Subscription.Status: UserSubscriptionStatus.Pending }
                    && operation.CreatedAt > now.AddMinutes(-15);
                var next = recentCheckout ? now.AddSeconds(15) : now.AddMinutes(5);
                if (await due.Where(item => item.Id == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.NextReconcileAt, next), ct) == 0)
                    continue;

                if (operation is { Status: SubscriptionOperationStatus.Uncertain } && externalId is null)
                {
                    var plan = operation.Subscription.Plan;
                    var terms = new SubscriptionCheckoutTerms(operation.Id.ToString("N"), operation.PayerEmail, plan.Price!.Value, plan.Currency);
                    externalId = (await checkout.FindAsync(terms, ct))?.Id;
                }
                if (externalId is not null) await SyncAsync(externalId, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Subscription reconciliation failed for {SubscriptionId} ({FailureType}).", id, error.GetType().Name);
            }
        }
    }

    private async Task SyncAsync(string externalId, CancellationToken ct)
    {
        var agreement = await gateway.GetAgreementAsync(externalId, ct);
        await ProcessAsync(agreement, null, ct);
    }

    private async Task ProcessAsync(ProviderAgreement agreement, IEnumerable<ProviderInvoice>? matchingInvoices, CancellationToken ct)
    {
        var id = await confirmation.AttachAgreementAsync(agreement, ct);
        if (id is null || agreement.PayerId is not > 0) return;
        var invoices = matchingInvoices ?? await gateway.FindInvoicesAsync(agreement.Id, null, ct);
        var appliedOrFuture = new HashSet<string>(StringComparer.Ordinal);
        if (matchingInvoices is null)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var paidThrough = await db.UserSubscriptions.Where(item => item.Id == id.Value)
                .Select(item => item.PaidThrough).SingleAsync(ct);
            var accepted = await db.PaymentRecords.Where(item => item.SubscriptionId == id.Value && item.Status == "approved"
                && (item.PeriodEnd <= now && item.PeriodEnd != paidThrough || item.PeriodStart > now))
                .Select(item => item.ExternalPaymentId).ToArrayAsync(ct);
            appliedOrFuture.UnionWith(accepted);
        }
        foreach (var invoice in invoices.Where(item => item.PaymentId.HasValue))
        {
            if (appliedOrFuture.Contains(invoice.PaymentId!.Value.ToString(CultureInfo.InvariantCulture))) continue;
            var payment = await gateway.GetPaymentAsync(invoice.PaymentId!.Value, ct);
            await confirmation.RecordAsync(id.Value, agreement, invoice, payment, ct);
        }
    }
}

internal sealed class SubscriptionReconciliationWorker(IServiceScopeFactory scopes, ILogger<SubscriptionReconciliationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>().ReconcileDueAsync(stoppingToken);
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("Subscription reconciliation scan failed ({FailureType}).", error.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
