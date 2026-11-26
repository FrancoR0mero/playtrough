using System.Data;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Contracts;

namespace Playtrough.Api.Services.Implementations;

public sealed class LibraryReports(AppDbContext db, TimeProvider clock)
{
    public async Task<LibraryReportDto> ReadAsync(int userId, LibraryReportQuery filter, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var entries = db.LibraryEntries.AsNoTracking().Where(entry => entry.UserId == userId);
        if (filter.Status is { } statusText)
        {
            var status = LibraryValues.ParseStatus(statusText);
            entries = entries.Where(entry => entry.Status == status);
        }
        var rows = from entry in entries
                   join game in db.Games.AsNoTracking() on entry.GameId equals game.Id
                   let metadataAvailable = game.MetadataExpiresAt == null || game.MetadataExpiresAt > now
                   select new
                   {
                       entry.Status, entry.GameId, game.Genres, MetadataAvailable = metadataAvailable,
                       ReleaseDate = metadataAvailable ? game.FirstReleaseDate : null,
                   };
        if (filter.FromYear is { } from)
        {
            var start = new DateOnly(from, 1, 1);
            rows = rows.Where(row => row.ReleaseDate >= start);
        }
        if (filter.ToYear is { } to)
        {
            var end = new DateOnly(to, 12, 31);
            rows = rows.Where(row => row.ReleaseDate <= end);
        }

        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = await db.Database.BeginTransactionAsync(isolation, ct);
        var states = await rows.GroupBy(row => row.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() }).ToArrayAsync(ct);
        var dates = await rows.Where(row => row.ReleaseDate != null).GroupBy(row => row.ReleaseDate)
            .Select(group => new { Date = group.Key, Count = group.Count() }).ToArrayAsync(ct);
        var ratings = await (from row in rows
                             join review in db.Reviews.AsNoTracking().Where(review => review.UserId == userId && !review.HiddenByModeration)
                                 on row.GameId equals review.GameId
                             group review by review.Rating into scores
                             select new { Rating = scores.Key, Count = scores.Count() }).ToArrayAsync(ct);
        // The catalogue stores genre lists as JSON. Group identical lists in SQL before expanding overlapping genres.
        var genreLists = await rows.Where(row => row.MetadataAvailable).GroupBy(row => row.Genres)
            .Select(group => new { Genres = group.Key, Count = group.Count() }).ToArrayAsync(ct);
        await snapshot.CommitAsync(ct);

        var total = states.Sum(state => state.Count);
        var byStatus = Enum.GetValues<LibraryStatus>().Select(status =>
            new LibraryReportStatus(LibraryValues.StatusValue(status), states.SingleOrDefault(state => state.Status == status)?.Count ?? 0)).ToArray();
        var byYear = dates.GroupBy(item => item.Date!.Value.Year).OrderBy(group => group.Key)
            .Select(group => new LibraryReportYear(group.Key, group.Sum(item => item.Count))).ToArray();
        var byRating = ratings.GroupBy(item => item.Rating).OrderBy(group => group.Key)
            .Select(group => new LibraryReportRating(group.Key, group.Sum(item => item.Count))).ToArray();
        var normalized = genreLists.Select(list => new
        {
            Genres = list.Genres.Select(genre => genre?.Trim()).OfType<string>().Where(genre => genre.Length > 0)
                .Order(StringComparer.Ordinal).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            list.Count,
        }).Where(list => list.Genres.Length > 0).ToArray();
        var byGenre = normalized.SelectMany(list => list.Genres.Select(genre => new { Genre = genre, list.Count }))
            .GroupBy(item => item.Genre, StringComparer.OrdinalIgnoreCase)
            .Select(group => new LibraryReportGenre(group.Select(item => item.Genre).Min(StringComparer.Ordinal)!, group.Sum(item => item.Count)))
            .OrderByDescending(item => item.Count).ThenBy(item => item.Genre, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(total, byStatus, byYear, byRating, byGenre, total - byYear.Sum(item => item.Count),
            total - byRating.Sum(item => item.Count), total - normalized.Sum(item => item.Count));
    }
}
