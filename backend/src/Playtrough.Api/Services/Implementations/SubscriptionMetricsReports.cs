using System.Data;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class SubscriptionMetricsReports(AppDbContext db, TimeProvider clock)
{
    internal async Task<SubscriptionMetricsReportDto> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var first = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        // Stored timestamps have microsecond precision. The next midnight belongs to the next day.
        var end = to.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1).AddTicks(-10);
        var now = clock.GetUtcNow().UtcDateTime;
        var asOf = end < now ? end : now;
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = await db.Database.BeginTransactionAsync(isolation, ct);

        var premiumIds = db.UserSubscriptions.Where(item => item.Plan.Code == SubscriptionPlanCode.Premium)
            .Select(item => item.Id);
        var states = db.SubscriptionStateHistory.AsNoTracking();
        var relevant = states.Where(item => premiumIds.Contains(item.SubscriptionId) && item.RecordedAt <= asOf
            && (item.RecordedAt >= first || (item.PaidThrough >= first || item.GraceUntil >= first)
                && !states.Any(next => next.SubscriptionId == item.SubscriptionId && next.RecordedAt < first
                    && (next.RecordedAt > item.RecordedAt || next.RecordedAt == item.RecordedAt && next.Id > item.Id))))
            .OrderBy(item => item.SubscriptionId).ThenBy(item => item.RecordedAt).ThenBy(item => item.Id)
            .Select(item => new State(item.SubscriptionId, item.RecordedAt, item.Status, item.PaidThrough, item.GraceUntil, item.Reason));
        var active = 0;
        var activations = 0;
        var losses = 0;
        var activity = new SubscriptionActivity(first, asOf);
        await foreach (var row in relevant.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (activity.SubscriptionId != row.SubscriptionId)
            {
                Count(activity);
                activity = new(first, asOf);
            }
            activity.Add(row);
        }
        Count(activity);

        var gross = await db.PaymentRecords.AsNoTracking()
            .Where(item => item.ApprovedAt >= first && item.ApprovedAt <= asOf && item.Status != "rejected"
                && premiumIds.Contains(item.SubscriptionId))
            .GroupBy(item => item.Currency)
            .Select(group => new { Currency = group.Key, Amount = group.Sum(item => item.Amount) })
            .ToDictionaryAsync(item => item.Currency, item => item.Amount, ct);
        var refunds = await db.SubscriptionPaymentRefunds.AsNoTracking()
            .Where(item => item.RecordedAt >= first && item.RecordedAt <= asOf && premiumIds.Contains(item.Payment.SubscriptionId))
            .GroupBy(item => item.Payment.Currency)
            .Select(group => new { Currency = group.Key, Amount = group.Sum(item => item.Amount) })
            .ToDictionaryAsync(item => item.Currency, item => item.Amount, ct);
        await snapshot.CommitAsync(ct);

        var currencies = gross.Keys.Union(refunds.Keys).Order(StringComparer.Ordinal)
            .Select(currency => new SubscriptionCurrencyTotals(currency, gross.GetValueOrDefault(currency),
                refunds.GetValueOrDefault(currency), gross.GetValueOrDefault(currency) - refunds.GetValueOrDefault(currency)))
            .ToArray();
        return new(from, to, asOf, active, activations, losses, currencies);

        void Count(SubscriptionActivity subscription)
        {
            subscription.Complete();
            if (subscription.Active) active++;
            if (subscription.Activated) activations++;
            if (subscription.LostAccess) losses++;
        }
    }

    private sealed record State(long SubscriptionId, DateTime RecordedAt, UserSubscriptionStatus Status,
        DateTime? PaidThrough, DateTime? GraceUntil, string Reason);

    private sealed class SubscriptionActivity(DateTime first, DateTime asOf)
    {
        private State? latest;
        private DateTime? accessEnd;
        public long? SubscriptionId => latest?.SubscriptionId;
        public bool Active => accessEnd > asOf;
        public bool Activated { get; private set; }
        public bool LostAccess { get; private set; }

        public void Add(State row)
        {
            // When rows share a timestamp, only the last state at that instant has duration.
            if (latest is not null && latest.RecordedAt < row.RecordedAt) Apply(latest);
            latest = row;
            if (row.RecordedAt >= first && row.Reason == "activation") Activated = true;
        }

        public void Complete()
        {
            if (latest is not null) Apply(latest);
            if (accessEnd is { } deadline && deadline <= asOf) RecordLoss(deadline);
        }

        private void Apply(State row)
        {
            var end = row.Status == UserSubscriptionStatus.Expired ? null
                : UserSubscription.AccessEndsAt(row.Status, row.PaidThrough, row.GraceUntil);
            if (accessEnd is { } previousEnd)
            {
                if (previousEnd < row.RecordedAt) RecordLoss(previousEnd);
                else if (end <= row.RecordedAt || end is null) RecordLoss(row.RecordedAt);
            }
            accessEnd = end > row.RecordedAt ? end : null;
        }

        private void RecordLoss(DateTime when)
        {
            if (when >= first) LostAccess = true;
        }
    }
}
