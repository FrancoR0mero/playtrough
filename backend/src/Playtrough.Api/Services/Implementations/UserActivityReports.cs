using System.Data;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class UserActivityReports(AppDbContext db)
{
    internal async Task<UserActivityReportDto> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var first = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1);
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = await db.Database.BeginTransactionAsync(isolation, ct);

        var registrations = await db.Users.AsNoTracking().Where(user => user.CreatedAt >= first && user.CreatedAt < end)
            .GroupBy(user => new { user.CreatedAt.Year, user.CreatedAt.Month })
            .Select(group => new { group.Key.Year, group.Key.Month, Count = group.Count() })
            .ToDictionaryAsync(item => new DateOnly(item.Year, item.Month, 1), item => item.Count, ct);
        var library = db.LibraryEvents.AsNoTracking().Where(item => item.RecordedAt >= first && item.RecordedAt < end
            && (item.Type == LibraryEventType.Added || item.Type == LibraryEventType.StatusChanged));
        var reviews = db.ReviewPublicationEvents.AsNoTracking().Where(item => item.RecordedAt >= first && item.RecordedAt < end);
        // UNION removes multiple events for the same user and month, including overlaps between the two sources.
        var active = await library.Select(item => new { item.UserId, item.RecordedAt.Year, item.RecordedAt.Month })
            .Union(reviews.Select(item => new { item.UserId, item.RecordedAt.Year, item.RecordedAt.Month }))
            .GroupBy(item => new { item.Year, item.Month })
            .Select(group => new { group.Key.Year, group.Key.Month, Count = group.Count() })
            .ToDictionaryAsync(item => new DateOnly(item.Year, item.Month, 1), item => item.Count, ct);
        var distinctUsers = await library.Select(item => item.UserId).Union(reviews.Select(item => item.UserId)).CountAsync(ct);
        await snapshot.CommitAsync(ct);

        var months = new List<UserActivityReportMonth>();
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
            months.Add(new(month, registrations.GetValueOrDefault(month), active.GetValueOrDefault(month)));
        return new(from, to, registrations.Values.Sum(), distinctUsers, months);
    }
}
