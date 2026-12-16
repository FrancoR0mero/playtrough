using System.Data;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Contracts;

namespace Playtrough.Api.Services.Implementations;

public sealed class OutcomeReports(AppDbContext db, TimeProvider clock)
{
    internal async Task<LibraryProgressReportDto> LibraryProgressAsync(int userId, DateOnly from, DateOnly to,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        await using var snapshot = await db.Database.BeginTransactionAsync(SnapshotIsolation, ct);
        var library = db.LibraryEntries.AsNoTracking().Where(item => item.UserId == userId);
        var counts = await library.Where(item => item.AddedAt >= start && item.AddedAt < end && item.AddedAt <= now)
            .GroupBy(item => item.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Status, row => row.Count, ct);
        LibraryReportStatus[] addedByStatus =
        [
            new(LibraryValues.StatusValue(LibraryStatus.Backlog), counts.GetValueOrDefault(LibraryStatus.Backlog)),
            new(LibraryValues.StatusValue(LibraryStatus.Playing), counts.GetValueOrDefault(LibraryStatus.Playing)),
            new(LibraryValues.StatusValue(LibraryStatus.Beaten),
                counts.GetValueOrDefault(LibraryStatus.Beaten) + counts.GetValueOrDefault(LibraryStatus.Completed)),
            new(LibraryValues.StatusValue(LibraryStatus.Abandoned), counts.GetValueOrDefault(LibraryStatus.Abandoned)),
        ];

        var backlog = library.Where(item => item.Status == LibraryStatus.Backlog);
        var backlogCount = await backlog.CountAsync(ct);
        var oldest = await (from item in backlog
                            join game in db.Games.AsNoTracking() on item.GameId equals game.Id
                            orderby item.AddedAt, item.Id
                            select new { game.Name, item.AddedAt }).Take(10).ToListAsync(ct);
        await snapshot.CommitAsync(ct);

        var items = oldest.Select(item =>
        {
            var day = DateOnly.FromDateTime(item.AddedAt);
            return new LibraryBacklogItem(item.Name, day, Math.Max(0, today.DayNumber - day.DayNumber));
        }).ToArray();
        return new(from, to, today, addedByStatus.Sum(row => row.Count), backlogCount, addedByStatus, items);
    }

    internal async Task<PremiumFunnelReportDto> PremiumFunnelAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        await using var snapshot = await db.Database.BeginTransactionAsync(SnapshotIsolation, ct);

        // The subscription operation has a unique contract ID and is reused on checkout retries.
        var cohort = db.SubscriptionOperations.AsNoTracking()
            .Where(item => item.Subscription.Plan.Code == SubscriptionPlanCode.Premium
                && item.CreatedAt >= start && item.CreatedAt < end && item.CreatedAt <= now);
        var started = await cohort.CountAsync(ct);
        var readyIds = cohort.Where(item => item.Status == SubscriptionOperationStatus.Ready
                || item.Subscription.ExternalSubscriptionId != null)
            .Select(item => item.SubscriptionId);
        var ready = await readyIds.CountAsync(ct);
        var payments = db.PaymentRecords.AsNoTracking()
            .Where(item => readyIds.Contains(item.SubscriptionId) && item.PeriodStart <= now
                && (item.ApprovedAt <= now || item.Status == "rejected"
                    && (item.ProviderUpdatedAt == null || item.ProviderUpdatedAt <= now)))
            .OrderBy(item => item.SubscriptionId).ThenBy(item => item.PeriodStart)
            .Select(item => new Payment(item.SubscriptionId, item.PeriodStart, item.PeriodEnd,
                item.ApprovedAt, item.Status == "rejected", item.ProviderUpdatedAt));
        var firstPayments = 0;
        var eligible = 0;
        var renewed = 0;
        var rejectedPeriods = 0;
        var recoveredPeriods = 0;
        var subscription = new List<Payment>();
        await foreach (var payment in payments.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (subscription.Count > 0 && subscription[0].SubscriptionId != payment.SubscriptionId)
            {
                Count(subscription);
                subscription.Clear();
            }
            subscription.Add(payment);
        }
        Count(subscription);
        await snapshot.CommitAsync(ct);
        return new(from, to, now, started, ready, firstPayments, eligible, renewed, rejectedPeriods, recoveredPeriods);

        void Count(List<Payment> rows)
        {
            var first = rows.FirstOrDefault(item => !item.IsRejected && item.ApprovedAt <= now);
            if (first is null) return;
            firstPayments++;
            var laterCycles = rows.Where(item => item.Start.Date > first.Start.Date)
                .GroupBy(item => item.Start.Date).ToArray();
            if (first.End > now && laterCycles.Length == 0) return;
            eligible++;
            var hasRenewal = false;
            foreach (var cycle in laterCycles)
            {
                var latestApproval = cycle.Where(item => !item.IsRejected && item.ApprovedAt <= now).Max(item => item.ApprovedAt);
                hasRenewal |= latestApproval.HasValue;
                var rejections = cycle.Where(item => item.IsRejected).ToArray();
                if (rejections.Length == 0) continue;
                rejectedPeriods++;
                var firstRejection = rejections.Min(item => item.UpdatedAt);
                if (latestApproval > firstRejection) recoveredPeriods++;
            }
            if (hasRenewal) renewed++;
        }
    }

    internal async Task<RecommendationUsefulnessReportDto> RecommendationUsefulnessAsync(DateOnly from, DateOnly to,
        CancellationToken ct)
    {
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var months = Months(from, to).ToDictionary(month => month,
            month => new RecommendationUsefulnessMonth(month, 0, 0, 0, 0, 0));
        var data = await db.RecommendationGenerations.AsNoTracking()
            .Where(item => item.CreatedAt >= start && item.CreatedAt < end)
            .Select(item => new
            {
                item.CreatedAt.Year, item.CreatedAt.Month,
                Suggested = item.Items.Count,
                Helpful = item.Items.Count(vote => vote.IsHelpful == true),
                Unhelpful = item.Items.Count(vote => vote.IsHelpful == false),
            })
            .GroupBy(item => new { item.Year, item.Month })
            .Select(group => new { group.Key.Year, group.Key.Month, Generations = group.Count(),
                Suggested = group.Sum(item => item.Suggested), Helpful = group.Sum(item => item.Helpful),
                Unhelpful = group.Sum(item => item.Unhelpful) }).ToListAsync(ct);
        foreach (var row in data)
        {
            var month = new DateOnly(row.Year, row.Month, 1);
            months[month] = new(month, row.Generations, row.Suggested, row.Helpful, row.Unhelpful,
                row.Suggested - row.Helpful - row.Unhelpful);
        }

        var result = months.Values.OrderBy(row => row.Month).ToArray();
        return new(from, to, result.Sum(row => row.Generations), result.Sum(row => row.Suggested),
            result.Sum(row => row.Helpful), result.Sum(row => row.Unhelpful), result.Sum(row => row.Unrated), result);
    }

    private IsolationLevel SnapshotIsolation => db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
        ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;

    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    private static IEnumerable<DateOnly> Months(DateOnly from, DateOnly to)
    {
        for (var month = FirstOfMonth(from); month <= to; month = month.AddMonths(1)) yield return month;
    }

    private sealed record Payment(long SubscriptionId, DateTime Start, DateTime End, DateTime? ApprovedAt,
        bool IsRejected, DateTime? UpdatedAt);
}
