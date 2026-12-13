using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

public sealed class SubscriptionCheckout(AppDbContext db, ISubscriptionPaymentGateway gateway,
    IOptions<SubscriptionCheckoutOptions> options, TimeProvider clock)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RecoveryDelay = TimeSpan.FromSeconds(5);

    internal async Task<(SubscriptionCheckoutDto? Checkout, string? Error)> StartAsync(
        int userId, StartSubscriptionCheckout request, CancellationToken ct)
    {
        if (!options.Value.Enabled) return (null, "checkout_disabled");
        var operation = await ExistingAsync(userId, request.IdempotencyKey, ct);
        if (operation is null)
        {
            var reservation = await ReserveAsync(userId, request, ct);
            if (reservation.Error is not null) return (null, reservation.Error);
            operation = reservation.Operation!;
        }

        if (operation.Subscription.Plan.Version != request.PlanVersion) return (null, "checkout_plan_changed");
        if (operation.Status == SubscriptionOperationStatus.Rejected) return (null, "checkout_rejected");
        if (operation.Subscription.Status != UserSubscriptionStatus.Pending) return (null, "checkout_subscription_exists");
        if (operation.Subscription.CancellationStatus == SubscriptionCancellationStatus.Pending) return (Response(null), null);
        if (operation.Subscription.ExternalStatus is not (null or "pending")) return (Response(null), null);
        if (operation.Status == SubscriptionOperationStatus.Ready) return (Response(operation.CheckoutUrl), null);

        var now = Now();
        var leaseId = Guid.NewGuid();
        var leaseUntil = now.Add(Lease);
        var jobs = db.SubscriptionOperations.Where(item => item.Id == operation.Id);
        var claimed = await jobs.Where(item => item.Status == operation.Status && (item.RetryAfter == null || item.RetryAfter <= now)
                && db.Users.Any(user => user.Id == userId && user.ClosedAt == null))
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, SubscriptionOperationStatus.Uncertain)
                .SetProperty(item => item.LeaseId, leaseId).SetProperty(item => item.RetryAfter, leaseUntil), ct);
        if (claimed == 0) return (Response(null), null);

        var plan = operation.Subscription.Plan;
        var terms = new SubscriptionCheckoutTerms(operation.Id.ToString("N"), operation.PayerEmail, plan.Price!.Value, plan.Currency);
        ProviderSubscription? result = null;
        var rejected = false;
        try
        {
            result = operation.Status == SubscriptionOperationStatus.Pending
                ? await gateway.CreateAsync(terms, ct) : await gateway.FindAsync(terms, ct);
        }
        catch (SubscriptionGatewayException error)
        {
            rejected = operation.Status == SubscriptionOperationStatus.Pending && error.Rejected;
        }

        var owned = jobs.Where(item => item.Status == SubscriptionOperationStatus.Uncertain && item.LeaseId == leaseId);
        if (result is null && !rejected)
        {
            var retryAt = Now().Add(RecoveryDelay);
            await owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.RetryAfter, retryAt)
                .SetProperty(item => item.LeaseId, (Guid?)null), ct);
            return (Response(null), null);
        }

        // The remote request has finished. Save its correlation and local checkout as one transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var finalStatus = rejected ? SubscriptionOperationStatus.Rejected : SubscriptionOperationStatus.Ready;
        var checkoutUrl = await db.Users.AnyAsync(user => user.Id == userId && user.ClosedAt == null, ct)
            ? result?.CheckoutUrl : null;
        var updated = await owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, finalStatus)
            .SetProperty(item => item.CheckoutUrl, checkoutUrl)
            .SetProperty(item => item.RetryAfter, (DateTime?)null).SetProperty(item => item.LeaseId, (Guid?)null), ct);
        if (updated == 0) return (Response(null), null);

        var subscriptions = db.UserSubscriptions.Where(item => item.Id == operation.SubscriptionId);
        if (rejected)
        {
            if (await subscriptions.Where(item => item.ExternalSubscriptionId == null)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, UserSubscriptionStatus.Expired)
                    .SetProperty(item => item.CheckoutOwnerId, (int?)null), ct) == 0)
                return (Response(null), null);
        }
        else
        {
            var externalId = result!.Id;
            var externalStatus = result.Status;
            if (await subscriptions.Where(item => item.ExternalSubscriptionId == null || item.ExternalSubscriptionId == externalId)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.ExternalSubscriptionId, externalId)
                    .SetProperty(item => item.ExternalStatus, item => item.ExternalVersion == null ? externalStatus : item.ExternalStatus), ct) == 0)
                return (Response(null), null);
        }
        await transaction.CommitAsync(ct);
        return rejected ? (null, "checkout_rejected") : (Response(checkoutUrl), null);
    }

    private async Task<(SubscriptionOperation? Operation, string? Error)> ReserveAsync(
        int userId, StartSubscriptionCheckout request, CancellationToken ct)
    {
        var current = await db.UserSubscriptions.AsNoTracking().Where(item => item.UserId == userId)
            .OrderByDescending(item => item.Id).FirstOrDefaultAsync(ct);
        if (current is not null && (current.Status is UserSubscriptionStatus.Pending or UserSubscriptionStatus.Active or UserSubscriptionStatus.PastDue
            || current.AccessEndsAt() > Now()))
        {
            // Another request may have saved the reservation since our first lookup.
            var existing = await ExistingAsync(userId, request.IdempotencyKey, ct);
            return existing is null ? (null, "checkout_subscription_exists") : (existing, null);
        }

        var plan = await db.SubscriptionPlans.AsNoTracking().Where(item => item.Code == SubscriptionPlanCode.Premium)
            .OrderByDescending(item => item.Version).FirstOrDefaultAsync(ct);
        if (plan is not { IsActive: true, Price: > 0, Interval: SubscriptionInterval.Month, Currency: "ARS" }
            || plan.Version != request.PlanVersion) return (null, "checkout_plan_changed");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.Where(item => item.Id == userId && item.ClosedAt == null).ExecuteUpdateAsync(
            update => update.SetProperty(item => item.ConcurrencyStamp, item => item.ConcurrencyStamp), ct);
        var email = await db.Users.Where(item => item.Id == userId && item.EmailConfirmed && item.ClosedAt == null)
            .Select(item => item.Email).SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(email)) return (null, "checkout_email_required");
        if (options.Value.SandboxBuyerEmail.Length > 0) email = options.Value.SandboxBuyerEmail;

        var subscription = new UserSubscription
        {
            UserId = userId, CheckoutOwnerId = userId, PlanId = plan.Id, Provider = MercadoPagoSubscriptionGateway.Provider,
        };
        var operation = new SubscriptionOperation
        {
            UserId = userId, Subscription = subscription, PayerEmail = email,
            IdempotencyKey = request.IdempotencyKey, CreatedAt = Now(),
        };
        db.SubscriptionOperations.Add(operation);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            db.Entry(operation).State = EntityState.Detached;
            db.Entry(subscription).State = EntityState.Detached;
            var existing = await ExistingAsync(userId, request.IdempotencyKey, ct);
            if (existing is not null) return (existing, null);
            throw;
        }
        return (await Operations().SingleAsync(item => item.Id == operation.Id, ct), null);
    }

    private IQueryable<SubscriptionOperation> Operations()
        => db.SubscriptionOperations.AsNoTracking().Include(item => item.Subscription).ThenInclude(item => item.Plan);

    private Task<SubscriptionOperation?> ExistingAsync(int userId, Guid key, CancellationToken ct)
        => Operations().Where(item => item.UserId == userId && (item.IdempotencyKey == key || item.Subscription.CheckoutOwnerId == userId))
            .OrderByDescending(item => item.IdempotencyKey == key).FirstOrDefaultAsync(ct);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
    private static SubscriptionCheckoutDto Response(string? url) => new(url is null ? "pending" : "ready", url);
}
