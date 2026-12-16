using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class GameTrendReports(AppDbContext db, TimeProvider clock)
{
    internal async Task<GameTrendsReportDto> ReadAsync(int viewerId, DateOnly previousFrom, DateOnly from, DateOnly to,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var previousStart = previousFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var publicUsers = PrivacyService.UnblockedUsers(db, viewerId)
            .Where(user => user.EmailConfirmed && !user.HiddenByModeration
                && user.ProfileVisibility == Visibility.Public && user.HistoryVisibility == Visibility.Public);

        // RecordedAt measures when the game was added in Playtrough, including historical
        // additions to entries since removed. Re-adding only counts once per account and period.
        var additions = from change in db.LibraryEvents.AsNoTracking()
                        join user in publicUsers on change.UserId equals user.Id
                        where change.Type == LibraryEventType.Added && change.RecordedAt >= previousStart
                            && change.RecordedAt < end && change.RecordedAt <= now
                        select new { change.GameId, change.UserId, Current = change.RecordedAt >= start };
        var counts = additions.Distinct()
            .GroupBy(item => item.GameId)
            .Select(group => new
            {
                GameId = group.Key,
                CurrentAdds = group.Count(item => item.Current),
                PreviousAdds = group.Count(item => !item.Current),
            });
        var ranking = from item in counts
                      join game in db.Games.AsNoTracking() on item.GameId equals game.Id
                      where item.CurrentAdds > 0
                      orderby item.CurrentAdds descending, (item.CurrentAdds - item.PreviousAdds) descending, game.Id
                      select new GameTrendRow(game.Id, game.Name, item.CurrentAdds, item.PreviousAdds);
        return new(from, to, previousFrom, from.AddDays(-1), await ranking.Take(10).ToListAsync(ct));
    }
}
