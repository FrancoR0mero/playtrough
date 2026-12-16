using System.Data;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class ReviewEngagementReports(AppDbContext db, TimeProvider clock)
{
    internal async Task<ReviewEngagementReportDto> ReadAsync(int viewerId, bool global,
        (DateOnly From, DateOnly To)? range, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = await db.Database.BeginTransactionAsync(isolation, ct);

        var reviews = db.Reviews.AsNoTracking().Where(review => !review.HiddenByModeration && review.CreatedAt <= now);
        if (range is { } period)
        {
            var start = period.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var end = period.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            reviews = reviews.Where(review => review.CreatedAt >= start && review.CreatedAt < end);
        }

        var authors = global
            ? PrivacyService.UnblockedUsers(db, viewerId).Where(author => author.ProfileVisibility == Visibility.Public
                && author.HistoryVisibility == Visibility.Public && author.EmailConfirmed && !author.HiddenByModeration)
            : db.Users.AsNoTracking().Where(author => author.Id == viewerId);
        // Community figures include reactions and comments from the visible linked post.
        var entries = db.TimelineEntries.AsNoTracking().Where(entry => entry.ReviewId != null);
        if (global) entries = entries.Where(entry => !entry.IsHidden);
        var metrics = from review in reviews
                      join author in authors on review.UserId equals author.Id
                      join entry in entries on (int?)review.Id equals entry.ReviewId into publication
                      from entry in publication.DefaultIfEmpty()
                      select new
                      {
                          ReviewId = review.Id, review.GameId, Username = author.UserName!, review.CreatedAt,
                          EntryId = (long?)entry.Id,
                          Likes = review.LikeCount + (global ? (int?)entry.LikeCount ?? 0 : 0),
                          Dislikes = review.DislikeCount + (global ? (int?)entry.DislikeCount ?? 0 : 0),
                          Comments = (int?)entry.CommentCount ?? 0,
                      };
        var totals = await metrics.GroupBy(_ => 1)
            .Select(group => new ReviewEngagementTotals(group.Count(), group.Sum(row => (long)row.Likes),
                group.Sum(row => (long)row.Dislikes), group.Sum(row => (long)row.Comments)))
            .SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0);

        var ranked = from row in metrics
                     join game in db.Games.AsNoTracking() on row.GameId equals game.Id
                     select new RankedReview
                     {
                         ReviewId = row.ReviewId, GameId = row.GameId, Game = game.Name, Username = row.Username,
                         CoverUrl = global ? game.CoverImageUrl : null,
                         PublishedAt = row.CreatedAt, EntryId = row.EntryId, Likes = row.Likes, Dislikes = row.Dislikes,
                         Comments = row.Comments,
                     };

        var byLikes = await TopAsync(ranked.Where(row => row.Likes > 0).OrderByDescending(row => row.Likes), ct);
        var byDislikes = await TopAsync(ranked.Where(row => row.Dislikes > 0).OrderByDescending(row => row.Dislikes), ct);
        var byComments = await TopAsync(ranked.Where(row => row.Comments > 0).OrderByDescending(row => row.Comments), ct);
        await snapshot.CommitAsync(ct);
        return new(range?.From, range?.To, totals, byLikes, byDislikes, byComments);
    }

    private static Task<List<ReviewEngagementRow>> TopAsync(IOrderedQueryable<RankedReview> ranking, CancellationToken ct)
        => ranking.ThenByDescending(row => row.PublishedAt).ThenByDescending(row => row.ReviewId).Take(10)
            .Select(row => new ReviewEngagementRow(row.ReviewId, row.GameId, row.Game, row.Username, row.PublishedAt,
                row.EntryId, row.Likes, row.Dislikes, row.Comments) { CoverUrl = row.CoverUrl }).ToListAsync(ct);

    private sealed class RankedReview
    {
        public int ReviewId { get; init; }
        public int GameId { get; init; }
        public required string Game { get; init; }
        public string? CoverUrl { get; init; }
        public required string Username { get; init; }
        public DateTime PublishedAt { get; init; }
        public long? EntryId { get; init; }
        public int Likes { get; init; }
        public int Dislikes { get; init; }
        public int Comments { get; init; }
    }
}
