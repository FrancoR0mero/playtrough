using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

internal enum ModerationVisibilityResult { Missing, Unchanged, Changed, VersionChanged }

internal readonly record struct ModerationVisibilityChange(
    ModerationVisibilityResult Result, ModerationContentState Before, ModerationContentState After)
{
    internal static ModerationVisibilityChange Unavailable =>
        new(ModerationVisibilityResult.Missing, ModerationContentState.Unavailable, ModerationContentState.Unavailable);

    internal static ModerationVisibilityChange Evaluate(ContentReportSnapshot snapshot, bool current, bool? desired, string? expectedVersion)
    {
        var previous = State(current);
        if (expectedVersion is not null && snapshot.GetVersion() != expectedVersion)
            return new(ModerationVisibilityResult.VersionChanged, previous, previous);
        if (!desired.HasValue || desired.Value == current)
            return new(ModerationVisibilityResult.Unchanged, previous, previous);
        return new(ModerationVisibilityResult.Changed, previous, State(desired.Value));
    }

    private static ModerationContentState State(bool hidden)
        => hidden ? ModerationContentState.HiddenByModeration : ModerationContentState.Visible;
}

public sealed class ContentModerationVisibility(AppDbContext db, TimelineCommentService timelineComments)
{
    internal Task<ModerationVisibilityResult> SetHiddenAsync(ReportContentType type, long id, bool hidden, CancellationToken ct)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var result = await ApplyAsync(type, id, hidden, null, token);
            await transaction.CommitAsync(token);
            return result.Result;
        }, ct);

    // The locks and the comparison protect the version observed by the reviewer until commit.
    internal Task<ModerationVisibilityChange> ApplyAsync(ReportContentType type, long id, bool? hidden,
        string? expectedVersion, CancellationToken ct, Guid? expectedRevision = null)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Changing moderation visibility requires a transaction.");

        return type switch
        {
            ReportContentType.Review => SetReviewAsync(id, hidden, expectedVersion, expectedRevision, ct),
            ReportContentType.Comment => SetCommentAsync(id, hidden, expectedVersion, expectedRevision, ct),
            ReportContentType.Message => SetMessageAsync(id, hidden, expectedVersion, ct),
            ReportContentType.Profile => SetProfileAsync(id, hidden, expectedVersion, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
    }

    private async Task<ModerationVisibilityChange> SetReviewAsync(long id, bool? hidden, string? expected, Guid? revision, CancellationToken ct)
    {
        var reviews = db.Reviews.AsNoTracking().Where(review => review.Id == id);
        var games = db.Games.Where(game => reviews.Any(review => review.GameId == game.Id));
        // Review authors take the same game-before-review locks when they change rating totals.
        await games.ExecuteUpdateAsync(setters => setters.SetProperty(game => game.RatingCount, game => game.RatingCount), ct);
        await reviews.ExecuteUpdateAsync(setters => setters.SetProperty(review => review.LikeCount, review => review.LikeCount), ct);
        var review = await reviews.SingleOrDefaultAsync(ct);
        if (review is null) return ModerationVisibilityChange.Unavailable;
        var snapshot = new ContentReportSnapshot(review.Id, review.UserId, review.Text, review.Rating, null, null,
            review.CreatedAt, review.EditedAt);
        var change = ModerationVisibilityChange.Evaluate(snapshot, review.HiddenByModeration, hidden,
            revision.HasValue && review.ModerationRevision != revision ? string.Empty : expected);
        if (change.Result != ModerationVisibilityResult.Changed) return change;

        var hide = change.After == ModerationContentState.HiddenByModeration;
        var nextToken = Guid.NewGuid();
        await reviews.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.HiddenByModeration, hide)
            .SetProperty(item => item.ConcurrencyToken, nextToken), ct);
        if (await ReviewService.UpdateRatingTotalsAsync(db.Games.Where(game => game.Id == review.GameId), review.Rating, add: !hide, ct) != 1)
            throw new InvalidOperationException("Review counters are inconsistent.");
        return change;
    }

    private async Task<ModerationVisibilityChange> SetCommentAsync(long id, bool? hidden, string? expected, Guid? revision, CancellationToken ct)
    {
        var comments = db.TimelineEntryComments.AsNoTracking().Where(comment => comment.Id == id);
        await TimelineEntryAccess.LockAsync(db.TimelineEntries.Where(entry => comments.Any(comment => comment.EntryId == entry.Id)), ct);
        var comment = await comments.SingleOrDefaultAsync(ct);
        if (comment is null) return ModerationVisibilityChange.Unavailable;
        var snapshot = new ContentReportSnapshot(comment.Id, comment.AuthorId, comment.Text, null, null, null,
            comment.CreatedAt, comment.EditedAt);
        var change = ModerationVisibilityChange.Evaluate(snapshot, comment.HiddenByModeration, hidden,
            revision.HasValue && comment.ModerationRevision != revision ? string.Empty : expected);
        if (change.Result != ModerationVisibilityResult.Changed) return change;

        var hide = change.After == ModerationContentState.HiddenByModeration;
        await comments.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.HiddenByModeration, hide), ct);
        await timelineComments.UpdateCountAsync(comment.EntryId, hide ? -1 : 1, ct);
        return change;
    }

    private async Task<ModerationVisibilityChange> SetMessageAsync(long id, bool? hidden, string? expected, CancellationToken ct)
    {
        var messages = db.GroupMessages.AsNoTracking().Where(message => message.Id == id);
        await messages.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.HiddenByModeration, item => item.HiddenByModeration), ct);
        var message = await messages.SingleOrDefaultAsync(ct);
        if (message is null || message.RemovedAt.HasValue) return ModerationVisibilityChange.Unavailable;
        var snapshot = new ContentReportSnapshot(message.Id, message.AuthorId, message.Text, null, null, null, message.CreatedAt, null);
        var change = ModerationVisibilityChange.Evaluate(snapshot, message.HiddenByModeration, hidden, expected);
        if (change.Result == ModerationVisibilityResult.Changed)
        {
            var hide = change.After == ModerationContentState.HiddenByModeration;
            await messages.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.HiddenByModeration, hide), ct);
        }
        return change;
    }

    private async Task<ModerationVisibilityChange> SetProfileAsync(long id, bool? hidden, string? expected, CancellationToken ct)
    {
        var users = db.Users.AsNoTracking().Where(user => user.Id == id);
        await users.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ConcurrencyStamp, item => item.ConcurrencyStamp), ct);
        var user = await users.Select(item => new { item.Id, item.UserName, item.Bio, item.AvatarFileName, item.HiddenByModeration })
            .SingleOrDefaultAsync(ct);
        if (user is null) return ModerationVisibilityChange.Unavailable;
        var snapshot = new ContentReportSnapshot(user.Id, user.Id, user.Bio, null, user.UserName, user.AvatarFileName, null, null);
        var change = ModerationVisibilityChange.Evaluate(snapshot, user.HiddenByModeration, hidden, expected);
        if (change.Result == ModerationVisibilityResult.Changed)
        {
            var hide = change.After == ModerationContentState.HiddenByModeration;
            var stamp = Guid.NewGuid().ToString();
            await users.ExecuteUpdateAsync(setters => setters.SetProperty(item => item.HiddenByModeration, hide)
                .SetProperty(item => item.ConcurrencyStamp, stamp), ct);
        }
        return change;
    }
}
