using System.Data;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class ActivityReports(AppDbContext db)
{
    internal async Task<ActivityReportDto> ReadAsync(int userId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (library, reviews) = await ReadDaysAsync(userId, from, to, ct);
        return Summarize(from, to, library, reviews);
    }

    internal async Task<(ActivityComparisonPeriod Current, ActivityComparisonPeriod Previous)> CompareAsync(
        int userId, DateOnly previousFrom, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (library, reviews) = await ReadDaysAsync(userId, previousFrom, to, ct);
        return (ToComparison(Summarize(from, to, library, reviews)),
            ToComparison(Summarize(previousFrom, from.AddDays(-1), library, reviews)));
    }

    private static ActivityComparisonPeriod ToComparison(ActivityReportDto report)
        => new(report.From, report.To, report.ActiveDays, report.EndingStreak, report.LongestStreak,
            report.Months.Sum(month => month.LibraryChanges), report.Months.Sum(month => month.ReviewsPublished));

    private async Task<(Dictionary<DateOnly, int> Library, Dictionary<DateOnly, int> Reviews)> ReadDaysAsync(
        int userId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var first = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1);
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = await db.Database.BeginTransactionAsync(isolation, ct);
        var library = await db.LibraryEvents.AsNoTracking().Where(item => item.UserId == userId
            && item.OccurredOn >= from && item.OccurredOn <= to
            && (item.Type == LibraryEventType.Added || item.Type == LibraryEventType.StatusChanged))
            .GroupBy(item => item.OccurredOn).Select(group => new { Day = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Day, item => item.Count, ct);
        var reviews = await db.ReviewPublicationEvents.AsNoTracking().Where(item => item.UserId == userId
            && item.RecordedAt >= first && item.RecordedAt < end)
            .GroupBy(item => item.RecordedAt.Date).Select(group => new { Day = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => DateOnly.FromDateTime(item.Day), item => item.Count, ct);
        await snapshot.CommitAsync(ct);
        return (library, reviews);
    }

    private static ActivityReportDto Summarize(DateOnly from, DateOnly to,
        IReadOnlyDictionary<DateOnly, int> library, IReadOnlyDictionary<DateOnly, int> reviews)
    {
        var months = new List<ActivityReportMonth>();
        var activeDays = 0;
        var streak = 0;
        var longest = 0;
        var current = new ActivityReportMonth(new(from.Year, from.Month, 1), 0, 0);
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (day.Month != current.Month.Month)
            {
                months.Add(current);
                current = new(new(day.Year, day.Month, 1), 0, 0);
            }
            var changes = library.GetValueOrDefault(day);
            var published = reviews.GetValueOrDefault(day);
            current = current with { LibraryChanges = current.LibraryChanges + changes, ReviewsPublished = current.ReviewsPublished + published };
            if (changes > 0 || published > 0)
            {
                activeDays++;
                longest = Math.Max(longest, ++streak);
            }
            else streak = 0;
        }
        months.Add(current);
        return new(from, to, activeDays, streak, longest, months);
    }
}
