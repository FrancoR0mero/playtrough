using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Interfaces;
using Playtrough.Api.Subscriptions;

namespace Playtrough.Api.Services.Implementations;

public sealed class AccountClosure(
    AppDbContext db, UserManager<ApplicationUser> users, SanctionConnections connections,
    IOptions<SubscriptionCheckoutOptions> checkout, IDataProtectionProvider protection, TimeProvider clock,
    TimelineCommentService timelineComments)
{
    internal const string ContactPurpose = "Playtrough.AccountClosureContact";
    internal const int ContactRetentionDays = 30;

    internal async Task<string> CloseAsync(int userId, string password, CancellationToken ct)
    {
        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var account = db.Users.Where(user => user.Id == userId && user.ClosedAt == null);
            if (await account.ExecuteUpdateAsync(update =>
                update.SetProperty(user => user.ConcurrencyStamp, user => user.ConcurrencyStamp), token) == 0)
                return "account_closed";

            var user = await account.AsNoTracking().SingleAsync(token);
            if (!await users.CheckPasswordAsync(user, password)) return "invalid_password";

            var now = clock.GetUtcNow().UtcDateTime;
            var payment = await PreparePremiumAsync(userId, now, token);
            if (payment is "checkout_in_progress" or "cancellation_unavailable") return payment;

            await EraseActivityAsync(userId, now, token);
            await db.UserRoles.Where(item => item.UserId == userId).ExecuteDeleteAsync(token);
            await db.UserClaims.Where(item => item.UserId == userId).ExecuteDeleteAsync(token);
            await db.UserLogins.Where(item => item.UserId == userId).ExecuteDeleteAsync(token);
            await db.UserTokens.Where(item => item.UserId == userId).ExecuteDeleteAsync(token);
            await db.RefreshTokens.Where(item => item.UserId == userId).ExecuteDeleteAsync(token);
            if (payment == "closed" && !await db.PaymentRecords.AnyAsync(item =>
                db.UserSubscriptions.Any(subscription => subscription.Id == item.SubscriptionId && subscription.UserId == userId), token)
                && !await db.ModerationCases.AnyAsync(item => item.ContentOwnerId == userId, token))
                await db.Set<TermsAcceptance>().Where(item => item.UserId == userId).ExecuteDeleteAsync(token);

            var contact = payment == "cancellation_pending" && user.Email is { Length: > 0 } address
                ? protection.CreateProtector(ContactPurpose).Protect(address) : null;
            await account.ExecuteUpdateAsync(update => update
                .SetProperty(item => item.ClosedAt, now)
                .SetProperty(item => item.ClosureContact, contact)
                .SetProperty(item => item.UserName, (string?)null)
                .SetProperty(item => item.NormalizedUserName, (string?)null)
                .SetProperty(item => item.Email, (string?)null)
                .SetProperty(item => item.NormalizedEmail, (string?)null)
                .SetProperty(item => item.EmailConfirmed, false)
                .SetProperty(item => item.PasswordHash, (string?)null)
                .SetProperty(item => item.SecurityStamp, Guid.NewGuid().ToString("N"))
                .SetProperty(item => item.ConcurrencyStamp, Guid.NewGuid().ToString("N"))
                .SetProperty(item => item.PhoneNumber, (string?)null)
                .SetProperty(item => item.PhoneNumberConfirmed, false)
                .SetProperty(item => item.AvatarFileName, (string?)null)
                .SetProperty(item => item.Bio, (string?)null)
                .SetProperty(item => item.PremiumTheme, (string?)null)
                .SetProperty(item => item.UsernameChangedAt, (DateTime?)null)
                .SetProperty(item => item.HiddenByModeration, true)
                .SetProperty(item => item.ProfileVisibility, Visibility.Private)
                .SetProperty(item => item.HistoryVisibility, Visibility.Private), token);

            if (user.AvatarFileName is { } key)
                await OutboxEvents.SaveAsync(db, userId, new ClosedAccountAvatar(key), now, token);
            await transaction.CommitAsync(token);
            return payment;
        }, ct);

        if (result is "closed" or "cancellation_pending") connections.Abort(userId);
        return result;
    }

    private async Task<string> PreparePremiumAsync(int userId, DateTime now, CancellationToken ct)
    {
        var operations = db.SubscriptionOperations.Where(item => item.UserId == userId);
        // A reserved checkout without a provider request can be retired. An in-flight one
        // needs its provider outcome before the account can safely be closed.
        await operations.Where(item => item.Status == SubscriptionOperationStatus.Pending).ExecuteUpdateAsync(
            update => update.SetProperty(item => item.Status, SubscriptionOperationStatus.Rejected), ct);
        if (await operations.AnyAsync(item => item.Status == SubscriptionOperationStatus.Uncertain
            && item.Subscription.ExternalSubscriptionId == null, ct))
            return "checkout_in_progress";

        var subscriptions = db.UserSubscriptions.Where(item => item.UserId == userId);
        var needsCancellation = subscriptions.Where(item => item.Provider == MercadoPagoSubscriptionGateway.Provider
            && item.ExternalSubscriptionId != null && item.CancellationStatus != SubscriptionCancellationStatus.Confirmed
            && item.Status != UserSubscriptionStatus.Canceled);
        var pending = await needsCancellation.AnyAsync(ct);
        if (pending && !checkout.Value.Enabled) return "cancellation_unavailable";

        await needsCancellation.Where(item => item.CancellationStatus != SubscriptionCancellationStatus.Pending)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.CancellationStatus, SubscriptionCancellationStatus.Pending)
                .SetProperty(item => item.CancellationRetryAt, now), ct);
        await subscriptions.Where(item => item.ExternalSubscriptionId == null).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.Status, UserSubscriptionStatus.Expired)
            .SetProperty(item => item.CheckoutOwnerId, (int?)null), ct);
        await operations.ExecuteUpdateAsync(update => update
            .SetProperty(item => item.PayerEmail, string.Empty)
            .SetProperty(item => item.CheckoutUrl, (string?)null)
            .SetProperty(item => item.LeaseId, (Guid?)null)
            .SetProperty(item => item.RetryAfter, (DateTime?)null), ct);
        return pending ? "cancellation_pending" : "closed";
    }

    private async Task EraseActivityAsync(int id, DateTime now, CancellationToken ct)
    {
        await RemoveModerationAsync(id, ct);
        await RemoveGroupsAsync(id, now, ct);
        await RemoveInteractionsAsync(id, ct);

        var reviews = db.Reviews.Where(item => item.UserId == id);
        foreach (var review in await reviews.Where(item => !item.HiddenByModeration)
            .Select(item => new { item.GameId, item.Rating }).OrderBy(item => item.GameId).ToArrayAsync(ct))
        {
            await db.Games.Where(game => game.Id == review.GameId && game.RatingCount > 0 && game.RatingSum >= review.Rating)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(game => game.RatingCount, game => game.RatingCount - 1)
                    .SetProperty(game => game.RatingSum, game => game.RatingSum - review.Rating), ct);
        }
        await reviews.ExecuteDeleteAsync(ct);
        await db.ReviewPublicationEvents.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.TimelineEntries.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.LibraryEvents.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.LibraryEntries.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.RecommendationGenerations.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.RecommendationUsage.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.Notifications.Where(item => item.RecipientId == id || item.ActorId == id).ExecuteDeleteAsync(ct);
        await db.NotificationPreferences.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.FriendRequests.Where(item => item.SenderId == id || item.ReceiverId == id).ExecuteDeleteAsync(ct);
        await db.Friendships.Where(item => item.UserLowId == id || item.UserHighId == id).ExecuteDeleteAsync(ct);
        await db.UserBlocks.Where(item => item.BlockerId == id || item.BlockedId == id).ExecuteDeleteAsync(ct);
    }

    private async Task RemoveGroupsAsync(int id, DateTime now, CancellationToken ct)
    {
        var owned = await db.SocialGroups.Where(item => item.OwnerId == id && item.DeletedAt == null)
            .Select(item => item.Id).OrderBy(groupId => groupId).ToArrayAsync(ct);
        foreach (var groupId in owned)
        {
            var group = db.SocialGroups.Where(item => item.Id == groupId && item.OwnerId == id && item.DeletedAt == null);
            await group.ExecuteUpdateAsync(update => update.SetProperty(item => item.ConcurrencyToken, Guid.NewGuid()), ct);
            var successor = await (from member in db.GroupMembers
                join user in db.Users on member.UserId equals user.Id
                where member.GroupId == groupId && member.UserId != id && member.RemovedAt == null && user.ClosedAt == null
                orderby member.JoinedAt, member.UserId
                select (int?)member.UserId).FirstOrDefaultAsync(ct);
            if (successor is { } owner)
                await group.ExecuteUpdateAsync(update => update.SetProperty(item => item.OwnerId, owner), ct);
            else
            {
                var photo = await group.Select(item => item.PhotoFileName).SingleOrDefaultAsync(ct);
                await group.ExecuteUpdateAsync(update => update.SetProperty(item => item.DeletedAt, now)
                    .SetProperty(item => item.Name, "Grupo cerrado").SetProperty(item => item.Description, string.Empty)
                    .SetProperty(item => item.PhotoFileName, (string?)null), ct);
                if (photo is { } key)
                    await OutboxEvents.SaveAsync(db, id, new ClosedAccountAvatar(key), now, ct);
            }
        }
        await db.GroupMessages.Where(item => item.AuthorId == id).ExecuteDeleteAsync(ct);
        await db.GroupMessageReceipts.Where(item => item.RecipientId == id).ExecuteDeleteAsync(ct);
        await db.GroupJoinRequests.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
        await db.GroupMembers.Where(item => item.UserId == id).ExecuteDeleteAsync(ct);
    }

    private async Task RemoveInteractionsAsync(int id, CancellationToken ct)
    {
        var reviewVotes = db.ReviewReactions.Where(item => item.UserId == id);
        var entryVotes = db.TimelineEntryReactions.Where(item => item.UserId == id);
        var commentVotes = db.TimelineEntryCommentReactions.Where(item => item.UserId == id);
        var comments = db.TimelineEntryComments.Where(item => item.AuthorId == id);

        await db.Reviews.Where(item => reviewVotes.Any(vote => vote.ReviewId == item.Id)).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.LikeCount, item => item.LikeCount - (item.LikeCount > 0 && reviewVotes.Any(vote => vote.ReviewId == item.Id && vote.Value == ReactionValue.Like) ? 1 : 0))
            .SetProperty(item => item.DislikeCount, item => item.DislikeCount - (item.DislikeCount > 0 && reviewVotes.Any(vote => vote.ReviewId == item.Id && vote.Value == ReactionValue.Dislike) ? 1 : 0)), ct);
        await db.TimelineEntries.Where(item => entryVotes.Any(vote => vote.EntryId == item.Id)).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.LikeCount, item => item.LikeCount - (item.LikeCount > 0 && entryVotes.Any(vote => vote.EntryId == item.Id && vote.Value == ReactionValue.Like) ? 1 : 0))
            .SetProperty(item => item.DislikeCount, item => item.DislikeCount - (item.DislikeCount > 0 && entryVotes.Any(vote => vote.EntryId == item.Id && vote.Value == ReactionValue.Dislike) ? 1 : 0)), ct);
        await db.TimelineEntryComments.Where(item => commentVotes.Any(vote => vote.CommentId == item.Id)).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.LikeCount, item => item.LikeCount - (item.LikeCount > 0 && commentVotes.Any(vote => vote.CommentId == item.Id && vote.Value == ReactionValue.Like) ? 1 : 0))
            .SetProperty(item => item.DislikeCount, item => item.DislikeCount - (item.DislikeCount > 0 && commentVotes.Any(vote => vote.CommentId == item.Id && vote.Value == ReactionValue.Dislike) ? 1 : 0)), ct);

        var visibleComments = await comments.Where(item => !item.HiddenByModeration)
            .GroupBy(item => item.EntryId).Select(items => new { EntryId = items.Key, Count = items.Count() })
            .OrderBy(item => item.EntryId).ToArrayAsync(ct);
        foreach (var removed in visibleComments)
            await timelineComments.UpdateCountAsync(removed.EntryId, -removed.Count, ct);

        await reviewVotes.ExecuteDeleteAsync(ct);
        await entryVotes.ExecuteDeleteAsync(ct);
        await commentVotes.ExecuteDeleteAsync(ct);
        await comments.ExecuteDeleteAsync(ct);
    }

    private async Task RemoveModerationAsync(int id, CancellationToken ct)
    {
        var finished = db.ModerationCases.Where(item => item.ContentOwnerId == id
            && (item.Status == ModerationCaseStatus.Resolved || item.Status == ModerationCaseStatus.Dismissed)
            && !db.ModerationAppeals.Any(appeal => appeal.Decision.CaseId == item.Id && appeal.Status == ModerationAppealStatus.Pending));
        var finishedIds = await finished.Select(item => item.Id).ToArrayAsync(ct);
        var reviewIds = db.Reviews.Where(item => item.UserId == id).Select(item => (long)item.Id);
        var commentIds = db.TimelineEntryComments.Where(item => item.AuthorId == id
            || db.TimelineEntries.Any(entry => entry.Id == item.EntryId && entry.UserId == id)).Select(item => item.Id);
        var messageIds = db.GroupMessages.Where(item => item.AuthorId == id).Select(item => item.Id);
        await db.ModerationAnalyses.Where(item => item.CaseId == null &&
            (item.ContentType == ReportContentType.Profile && item.ContentId == id
            || item.ContentType == ReportContentType.Review && reviewIds.Contains(item.ContentId)
            || item.ContentType == ReportContentType.Comment && commentIds.Contains(item.ContentId)
            || item.ContentType == ReportContentType.Message && messageIds.Contains(item.ContentId))).ExecuteDeleteAsync(ct);
        await db.ContentReports.Where(item => item.ReporterId == id).ExecuteUpdateAsync(
            update => update.SetProperty(item => item.Evidence, (string?)null), ct);
        foreach (var cases in finishedIds.Chunk(250))
        {
            await db.ContentReports.Where(item => cases.Contains(item.CaseId)).ExecuteDeleteAsync(ct);
            await db.ModerationAnalyses.Where(item => item.CaseId != null && cases.Contains(item.CaseId.Value))
                .ExecuteDeleteAsync(ct);
            var decisions = db.ModerationDecisions.Where(item => cases.Contains(item.CaseId));
            await db.ModerationAppeals.Where(item => decisions.Any(decision => decision.Id == item.DecisionId))
                .ExecuteDeleteAsync(ct);
            await decisions.ExecuteDeleteAsync(ct);
            await db.ModerationCases.Where(item => cases.Contains(item.Id)).ExecuteDeleteAsync(ct);
        }
    }
}

internal sealed record AccountClosurePremiumCanceled(int UserId) : IDomainEvent;
internal sealed record ClosedAccountAvatar(string Key) : IDomainEvent;

internal sealed class AccountClosureEmailHandler(AppDbContext db, IDataProtectionProvider protection, IEmailSender email)
    : IOutboxHandler
{
    public string EventType => nameof(AccountClosurePremiumCanceled);

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var change = JsonSerializer.Deserialize<AccountClosurePremiumCanceled>(message.Payload, OutboxEvents.Json)!;
        var account = db.Users.Where(user => user.Id == change.UserId && user.ClosedAt != null);
        var contact = await account.Select(user => user.ClosureContact).SingleOrDefaultAsync(ct);
        if (contact is null) return;
        var recipient = protection.CreateProtector(AccountClosure.ContactPurpose).Unprotect(contact);
        const string text = "Tu cuenta de Playtrough está cerrada y Mercado Pago confirmó la cancelación de las próximas renovaciones de Premium.";
        await email.SendAsync(recipient, "Playtrough: renovación cancelada", $"<p>{text}</p>", text, ct);
        await account.ExecuteUpdateAsync(update => update.SetProperty(user => user.ClosureContact, (string?)null), ct);
    }
}

internal sealed class ClosedAccountAvatarHandler(IAvatarStorage storage) : IOutboxHandler
{
    public string EventType => nameof(ClosedAccountAvatar);

    public Task HandleAsync(OutboxMessage message, CancellationToken ct) =>
        storage.DeleteAsync(JsonSerializer.Deserialize<ClosedAccountAvatar>(message.Payload, OutboxEvents.Json)!.Key, ct);
}
