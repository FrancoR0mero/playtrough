using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

internal enum ModerationVisibilityResult { Missing, Unchanged, Changed }

internal sealed class ContentModerationVisibility(AppDbContext db, TimelineCommentService timelineComments)
{
    internal Task<ModerationVisibilityResult> SetHiddenAsync(ReportContentType type, long id, bool hidden, CancellationToken ct)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var result = await ApplyAsync(type, id, hidden, token);
            await transaction.CommitAsync(token);
            return result;
        }, ct);

    // Use the caller's transaction so a moderation decision can share this update and its counters.
    internal async Task<ModerationVisibilityResult> ApplyAsync(ReportContentType type, long id, bool hidden, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Changing moderation visibility requires a transaction.");

        switch (type)
        {
            case ReportContentType.Review:
                return await SetReviewAsync(id, hidden, ct);
            case ReportContentType.Comment:
                return await SetCommentAsync(id, hidden, ct);
            case ReportContentType.Message:
                var messages = db.GroupMessages.Where(message => message.Id == id);
                if (await messages.Where(message => message.HiddenByModeration != hidden)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(message => message.HiddenByModeration, hidden), ct) == 1)
                    return ModerationVisibilityResult.Changed;
                return Existing(await messages.AnyAsync(ct));
            case ReportContentType.Profile:
                var users = db.Users.Where(user => user.Id == id);
                var stamp = Guid.NewGuid().ToString();
                if (await users.Where(user => user.HiddenByModeration != hidden).ExecuteUpdateAsync(setters => setters
                        .SetProperty(user => user.HiddenByModeration, hidden).SetProperty(user => user.ConcurrencyStamp, stamp), ct) == 1)
                    return ModerationVisibilityResult.Changed;
                return Existing(await users.AnyAsync(ct));
            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }

    private async Task<ModerationVisibilityResult> SetReviewAsync(long id, bool hidden, CancellationToken ct)
    {
        var reviews = db.Reviews.Where(review => review.Id == id);
        var games = db.Games.Where(game => reviews.Any(review => review.GameId == game.Id));
        // Review authors use the same game-before-review lock order for rating updates.
        await games.ExecuteUpdateAsync(setters => setters.SetProperty(game => game.RatingCount, game => game.RatingCount), ct);
        var review = await reviews.Select(item => new { item.GameId, item.Rating, item.HiddenByModeration, item.ConcurrencyToken })
            .SingleOrDefaultAsync(ct);
        if (review is null) return ModerationVisibilityResult.Missing;
        if (review.HiddenByModeration == hidden) return ModerationVisibilityResult.Unchanged;

        var nextToken = Guid.NewGuid();
        if (await reviews.Where(item => item.ConcurrencyToken == review.ConcurrencyToken).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.HiddenByModeration, hidden).SetProperty(item => item.ConcurrencyToken, nextToken), ct) != 1)
            throw new DbUpdateConcurrencyException("The review changed during moderation.");

        if (await ReviewService.UpdateRatingTotalsAsync(db.Games.Where(game => game.Id == review.GameId), review.Rating, add: !hidden, ct) != 1)
            throw new InvalidOperationException("Review counters are inconsistent.");
        return ModerationVisibilityResult.Changed;
    }

    private async Task<ModerationVisibilityResult> SetCommentAsync(long id, bool hidden, CancellationToken ct)
    {
        var comments = db.TimelineEntryComments.Where(comment => comment.Id == id);
        await TimelineEntryAccess.LockAsync(db.TimelineEntries.Where(entry => comments.Any(comment => comment.EntryId == entry.Id)), ct);
        var entryId = await comments.Select(comment => (long?)comment.EntryId).SingleOrDefaultAsync(ct);
        if (entryId is null) return ModerationVisibilityResult.Missing;
        if (await comments.Where(comment => comment.HiddenByModeration != hidden)
            .ExecuteUpdateAsync(setters => setters.SetProperty(comment => comment.HiddenByModeration, hidden), ct) == 0)
            return ModerationVisibilityResult.Unchanged;

        await timelineComments.UpdateCountAsync(entryId.Value, hidden ? -1 : 1, ct);
        return ModerationVisibilityResult.Changed;
    }

    private static ModerationVisibilityResult Existing(bool exists)
        => exists ? ModerationVisibilityResult.Unchanged : ModerationVisibilityResult.Missing;
}
