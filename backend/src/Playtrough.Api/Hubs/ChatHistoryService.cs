using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Hubs;

public sealed class ChatHistoryService(AppDbContext db, GroupAccess access, TimeProvider clock)
{
    public async Task<ChatHistoryPageDto?> ListAsync(int groupId, int viewer, long? before, long? after,
        long? through, int limit, CancellationToken ct)
    {
        var visible = from message in db.GroupMessages.AsNoTracking()
                      join author in PrivacyService.UnblockedUsers(db, viewer) on message.AuthorId equals author.Id
                      where message.GroupId == groupId && !message.HiddenByModeration
                      select new { Message = message, author.UserName };
        var eligible = visible;
        if (before is { } older) eligible = eligible.Where(row => row.Message.Id < older);
        if (after is { } newer) eligible = eligible.Where(row => row.Message.Id > newer);
        if (through is { } upper) eligible = eligible.Where(row => row.Message.Id <= upper);

        var page = after is null ? eligible.OrderByDescending(row => row.Message.Id) : eligible.OrderBy(row => row.Message.Id);
        // Membership, page and catch-up bound all come from the same statement.
        var result = await (from groupRow in access.MemberGroups(viewer).Where(item => item.Id == groupId)
                            join row in page.Take(limit + 1) on groupRow.Id equals row.Message.GroupId into rows
                            from row in rows.DefaultIfEmpty()
                            select new
                            {
                                row.Message, row.UserName,
                                Delivered = row.Message.AuthorId == viewer
                                    && db.GroupMessageReceipts.Any(receipt => receipt.MessageId == row.Message.Id)
                                    && !db.GroupMessageReceipts.Any(receipt => receipt.MessageId == row.Message.Id && receipt.ReceivedAt == null),
                                Latest = after != null && through == null
                                    ? visible.OrderByDescending(item => item.Message.Id).Select(item => item.Message.Id).FirstOrDefault()
                                    : 0L,
                            }).ToListAsync(ct);
        if (result.Count == 0) return null;

        var present = result.Where(row => row.Message is not null);
        var ordered = after is null ? present.OrderByDescending(row => row.Message.Id) : present.OrderBy(row => row.Message.Id);
        var selected = ordered.Take(limit).ToArray();
        var themes = await EntitlementService.ReadPremiumThemesAsync(db, clock,
            selected.Where(row => row.Message.RemovedAt is null).Select(row => row.Message.AuthorId), ct);
        var items = selected.Select(row => ChatMessageService.ToDto(row.Message, row.UserName!, row.Delivered,
            themes.GetValueOrDefault(row.Message.AuthorId))).ToArray();
        var next = result.Count > limit ? items[^1].Id : null;
        string? bound = before is not null ? null : after is { } checkpoint
            ? Cursor(through ?? Math.Max(checkpoint, result[0].Latest))
            : items.FirstOrDefault()?.Id ?? "0";
        if (after is null) Array.Reverse(items);
        return new ChatHistoryPageDto(items, next, bound);
    }

    private static string Cursor(long id) => id.ToString(CultureInfo.InvariantCulture);

    internal async Task<IReadOnlyList<ChatMessageStateDto>?> ReadStateAsync(int groupId, int viewer, long[] ids, CancellationToken ct)
    {
        var visible = from message in db.GroupMessages.AsNoTracking()
                      join author in PrivacyService.UnblockedUsers(db, viewer) on message.AuthorId equals author.Id
                      where message.GroupId == groupId && !message.HiddenByModeration && ids.Contains(message.Id)
                      select new { message.GroupId, message.Id, message.RemovedAt, message.AuthorId };
        var result = await (from groupRow in access.MemberGroups(viewer).Where(item => item.Id == groupId)
                            join row in visible on groupRow.Id equals row.GroupId into rows
                            from row in rows.DefaultIfEmpty()
                            select new
                            {
                                Id = (long?)row.Id, AuthorId = (int?)row.AuthorId, row.RemovedAt,
                                Delivered = row.AuthorId == viewer && db.GroupMessageReceipts.Any(receipt => receipt.MessageId == row.Id)
                                    && !db.GroupMessageReceipts.Any(receipt => receipt.MessageId == row.Id && receipt.ReceivedAt == null),
                            }).ToListAsync(ct);
        if (result.Count == 0) return null;
        var visibleRows = result.Where(row => row.Id.HasValue).ToArray();
        var themes = await EntitlementService.ReadPremiumThemesAsync(db, clock,
            visibleRows.Where(row => row.RemovedAt is null).Select(row => row.AuthorId!.Value), ct);
        return visibleRows.Select(row => new ChatMessageStateDto(Cursor(row.Id!.Value), row.RemovedAt, row.Delivered)
        {
            PremiumTheme = row.RemovedAt is null ? themes.GetValueOrDefault(row.AuthorId!.Value) : null,
        }).ToArray();
    }
}
