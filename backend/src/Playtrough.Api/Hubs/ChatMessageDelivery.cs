using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Hubs;

internal sealed class ChatMessageDelivery(AppDbContext db, GroupAccess access, ChatConnections connections, IHubContext<ChatHub> hub,
    string eventType, TimeProvider clock)
    : IOutboxHandler
{
    public string EventType => eventType;

    public Task HandleAsync(OutboxMessage item, CancellationToken ct)
    {
        var change = JsonSerializer.Deserialize<ChatMessageReference>(item.Payload, ChatMessageService.EventJson)
            ?? throw new InvalidOperationException("Invalid chat event.");
        return connections.InGroupAsync(change.GroupId, async () =>
        {
            var row = await (from message in db.GroupMessages.AsNoTracking()
                             join active in access.ActiveGroups() on message.GroupId equals active.Id
                             join author in db.Users.AsNoTracking() on message.AuthorId equals author.Id
                             where message.Id == change.MessageId && message.GroupId == change.GroupId && !message.HiddenByModeration
                             select new { Message = message, author.UserName }).SingleOrDefaultAsync(ct);
            var removal = eventType == nameof(ChatMessageRemoved);
            if (row is null || row.Message.RemovedAt.HasValue != removal) return false;

            var recipients = await (from member in access.ActiveMembers()
                                    join user in PrivacyService.UnblockedUsers(db, row.Message.AuthorId) on member.UserId equals user.Id
                                    where member.GroupId == change.GroupId && !SanctionAccess.Active(db, clock.GetUtcNow().UtcDateTime)
                                        .Any(item => item.UserId == member.UserId)
                                    select member.UserId).ToListAsync(ct);
            var destinations = connections.Destinations(change.GroupId, recipients.ToHashSet());
            if (destinations.Length != 0)
            {
                var theme = removal ? null : await EntitlementService.ReadPremiumThemeAsync(db, clock, row.Message.AuthorId, ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await hub.Clients.Clients(destinations).SendAsync(removal ? "MessageRemoved" : "MessageCreated",
                    ChatMessageService.ToDto(row.Message, row.UserName!, premiumTheme: theme), timeout.Token);
            }
            return true;
        }, ct);
    }
}
