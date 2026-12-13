using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Events;
using Playtrough.Api.Models;
using Playtrough.Api.Services;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Hubs;

public sealed class ChatMessageService(AppDbContext db, GroupAccess access, ChatConnections connections,
    ChatSendLimits limits, TimeProvider clock, SanctionAccess sanctions)
{
    internal static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web);

    internal Task<IReadOnlyList<ChatParticipantDto>> JoinAsync(int groupId, int user, string connection, CancellationToken ct)
        => connections.InGroupAsync(groupId, async () =>
        {
            await RequireMembership(groupId, user, ct);
            ct.ThrowIfCancellationRequested();
            if (!connections.Subscribe(connection, groupId, user)) throw new HubException("chat_already_subscribed");
            return await PresenceAsync(groupId, user, ct);
        }, ct);

    internal Task<IReadOnlyList<ChatParticipantDto>?> ReadPresenceAsync(int groupId, int user, string connection, CancellationToken ct)
        => connections.InGroupAsync<IReadOnlyList<ChatParticipantDto>?>(groupId, async () =>
        {
            if (!connections.IsSubscribed(connection, groupId, user)) throw new HubException("chat_not_available");
            if (!connections.TakePresenceSnapshot(connection, clock.GetUtcNow())) return null;
            await RequireMembership(groupId, user, ct);
            return await PresenceAsync(groupId, user, ct);
        }, ct);

    internal Task SetTypingAsync(int groupId, int user, string connection, bool typing, CancellationToken ct)
        => connections.InGroupAsync(groupId, async () =>
        {
            if (!connections.IsSubscribed(connection, groupId, user)) throw new HubException("chat_not_available");
            var now = clock.GetUtcNow();
            if (typing)
            {
                if (!connections.TakeTypingUpdate(connection, now)) return false;
                await RequireMembership(groupId, user, ct);
            }
            connections.SetTyping(connection, typing ? now.AddSeconds(5) : default);
            return true;
        }, ct);

    private async Task<IReadOnlyList<ChatParticipantDto>> PresenceAsync(int groupId, int viewer, CancellationToken ct)
    {
        var participants = connections.Participants(groupId, clock.GetUtcNow());
        if (participants.Count == 0) return [];
        var ids = participants.Keys.ToArray();
        var visible = await (from member in access.ActiveMembers()
                             join user in PrivacyService.UnblockedUsers(db, viewer) on member.UserId equals user.Id
                             where member.GroupId == groupId && ids.Contains(user.Id)
                             orderby user.UserName, user.Id
                             select new { user.Id, user.UserName }).ToListAsync(ct);
        return visible.Select(user => new ChatParticipantDto(user.Id, user.UserName!, user.Id != viewer && participants[user.Id])).ToArray();
    }

    internal Task<ChatMessageDto> SendAsync(int groupId, int user, string connection, Guid clientId, string? text, CancellationToken ct)
    {
        if (!connections.IsSubscribed(connection, groupId, user)) throw new HubException("chat_not_available");
        var clean = PlainText.Sanitize(text);
        if (clientId == Guid.Empty || clean is null || clean.EnumerateRunes().Count() > GroupMessage.MaxTextLength)
            throw new HubException("chat_invalid_message");
        if (!limits.TryAcquire(user)) throw new HubException("chat_rate_limited");

        return connections.InGroupAsync(groupId, async () =>
        {
            if (!connections.IsSubscribed(connection, groupId, user)) throw new HubException("chat_not_available");
            await RequireMembership(groupId, user, ct);
            var username = await db.Users.Where(item => item.Id == user).Select(item => item.UserName).SingleAsync(ct);
            var theme = await EntitlementService.ReadPremiumThemeAsync(db, clock, user, ct);
            var existing = await FindAsync(user, clientId, ct);
            if (existing is not null) return Replay(existing, groupId, clean, username!, theme);
            try
            {
                var sent = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    if (await sanctions.LockAndFindAsync(user, ct) is not null)
                        throw new HubException("account_suspended");
                    if (await sanctions.IsClosedAsync(user, ct))
                        throw new HubException("account_closed");
                    var now = clock.GetUtcNow().UtcDateTime;
                    var message = new GroupMessage
                    {
                        GroupId = groupId, AuthorId = user, ClientMessageId = clientId, Text = clean,
                        CreatedAt = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc),
                    };
                    try
                    {
                        db.GroupMessages.Add(message);
                        await db.SaveChangesAsync(ct);
                        var recipients = await (from member in access.ActiveMembers()
                                                join account in PrivacyService.UnblockedUsers(db, user) on member.UserId equals account.Id
                                                where member.GroupId == groupId && member.UserId != user
                                                select member.UserId).ToListAsync(ct);
                        db.GroupMessageReceipts.AddRange(recipients.Select(recipient => new GroupMessageReceipt
                        {
                            MessageId = message.Id, RecipientId = recipient,
                        }));
                        Record(new ChatMessageCreated(groupId, message.Id), message.CreatedAt);
                        await db.SaveChangesAsync(ct);
                        await transaction.CommitAsync(ct);
                        return message;
                    }
                    catch
                    {
                        db.ChangeTracker.Clear();
                        throw;
                    }
                });
                return ToDto(sent, username!, premiumTheme: theme);
            }
            catch (DbUpdateException)
            {
                // A connection for another group can race on the author/client UUID.
                var winner = await FindAsync(user, clientId, ct);
                if (winner is null) throw;
                return Replay(winner, groupId, clean, username!, theme);
            }
        }, ct);
    }

    internal Task AcknowledgeAsync(int groupId, int user, string connection, long[] ids, CancellationToken ct)
        => connections.InGroupAsync(groupId, async () =>
        {
            if (!connections.IsSubscribed(connection, groupId, user)) throw new HubException("chat_not_available");
            await RequireMembership(groupId, user, ct);
            var authors = PrivacyService.UnblockedUsers(db, user);
            var messages = db.GroupMessages.AsNoTracking().Where(message => message.GroupId == groupId
                && message.RemovedAt == null && !message.HiddenByModeration && ids.Contains(message.Id) && authors.Any(author => author.Id == message.AuthorId));
            var receipts = db.GroupMessageReceipts.Where(receipt => receipt.RecipientId == user && receipt.ReceivedAt == null
                && messages.Any(message => message.Id == receipt.MessageId));
            var pending = await receipts.Select(receipt => receipt.MessageId).ToArrayAsync(ct);
            if (pending.Length == 0) return true;
            var now = clock.GetUtcNow().UtcDateTime;
            await receipts.ExecuteUpdateAsync(setters => setters.SetProperty(receipt => receipt.ReceivedAt, now), ct);
            var completed = await messages.Where(message => pending.Contains(message.Id)
                && !db.GroupMessageReceipts.Any(receipt => receipt.MessageId == message.Id && receipt.ReceivedAt == null))
                .Select(message => new { message.Id, message.AuthorId }).ToListAsync(ct);
            foreach (var author in completed.GroupBy(message => message.AuthorId))
                await connections.NotifyDeliveredAsync(groupId, author.Key,
                    author.Select(message => message.Id.ToString(CultureInfo.InvariantCulture)).ToArray());
            return true;
        }, ct);

    internal Task<ChatMessageStateDto?> RemoveAsync(int groupId, long messageId, int actor, CancellationToken ct)
        => connections.InGroupAsync(groupId, () => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var allowed = db.GroupMessages.Where(message => message.GroupId == groupId && message.Id == messageId
                && access.MemberGroups(actor).Any(group => group.Id == groupId &&
                    (group.OwnerId == actor || message.AuthorId == actor)));
            var now = clock.GetUtcNow().UtcDateTime;
            var changed = await allowed.Where(message => message.RemovedAt == null).ExecuteUpdateAsync(update => update
                .SetProperty(message => message.RemovedAt, now)
                .SetProperty(message => message.RemovedByUserId, actor), ct);
            var removedAt = await allowed.Select(message => message.RemovedAt).SingleOrDefaultAsync(ct);
            if (removedAt is null) return null;
            if (changed == 1)
            {
                var eventRow = Record(new ChatMessageRemoved(groupId, messageId), removedAt.Value);
                try { await db.SaveChangesAsync(ct); }
                finally { db.Entry(eventRow).State = EntityState.Detached; }
            }
            await transaction.CommitAsync(ct);
            return new ChatMessageStateDto(messageId.ToString(CultureInfo.InvariantCulture), removedAt);
        }), ct);

    private OutboxMessage Record<T>(T change, DateTime occurredAt) where T : ChatMessageReference, IDomainEvent
    {
        var row = new OutboxMessage
        {
            Id = Guid.NewGuid(), Type = typeof(T).Name, AggregateId = change.GroupId.ToString(CultureInfo.InvariantCulture),
            Payload = JsonSerializer.Serialize(change, EventJson), OccurredAt = occurredAt,
        };
        db.OutboxMessages.Add(row);
        return row;
    }

    private async Task RequireMembership(int groupId, int user, CancellationToken ct)
    {
        if (!await access.MemberGroups(user).AnyAsync(group => group.Id == groupId, ct))
            throw new HubException("chat_not_available");
    }

    private Task<GroupMessage?> FindAsync(int author, Guid clientId, CancellationToken ct)
        => db.GroupMessages.AsNoTracking().SingleOrDefaultAsync(item => item.AuthorId == author && item.ClientMessageId == clientId, ct);

    private static ChatMessageDto Replay(GroupMessage message, int groupId, string text, string username, string? premiumTheme)
    {
        if (message.HiddenByModeration) throw new HubException("chat_not_available");
        return message.GroupId == groupId && string.Equals(message.Text, text, StringComparison.Ordinal)
            ? ToDto(message, username, premiumTheme: premiumTheme) : throw new HubException("chat_message_id_conflict");
    }

    internal static ChatMessageDto ToDto(GroupMessage message, string username, bool delivered = false, string? premiumTheme = null)
        => new(message.Id.ToString(CultureInfo.InvariantCulture), message.GroupId, message.AuthorId, username,
            message.RemovedAt.HasValue || message.HiddenByModeration ? null : message.Text, message.CreatedAt, message.RemovedAt, delivered,
            message.ClientMessageId)
        {
            PremiumTheme = message.RemovedAt.HasValue || message.HiddenByModeration ? null : premiumTheme,
        };
}

internal record ChatMessageReference(int GroupId, long MessageId);
internal sealed record ChatMessageCreated(int GroupId, long MessageId) : ChatMessageReference(GroupId, MessageId), IDomainEvent;
internal sealed record ChatMessageRemoved(int GroupId, long MessageId) : ChatMessageReference(GroupId, MessageId), IDomainEvent;
