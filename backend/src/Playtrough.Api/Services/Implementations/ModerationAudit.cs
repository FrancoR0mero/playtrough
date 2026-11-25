using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;

namespace Playtrough.Api.Services.Implementations;

public sealed class ModerationAudit(AppDbContext db)
{
    internal async Task<ModerationPage<ModerationAuditItem>> ListAsync(int admin, ModerationAuditRequest request, CancellationToken ct)
    {
        var decisions = db.ModerationDecisions.AsNoTracking();
        if (request.Action is { } action) decisions = decisions.Where(item => item.Action == action);
        if (request.Source is { } source) decisions = decisions.Where(item => item.Source == source);
        if (request.ActorId is { } actorId) decisions = decisions.Where(item => item.ActorId == actorId);
        if (request.CaseId is { } caseId) decisions = decisions.Where(item => item.CaseId == caseId);
        if (request.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            decisions = decisions.Where(item => item.CreatedAt >= start);
        }
        if (request.To is { } to && to != DateOnly.MaxValue)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            decisions = decisions.Where(item => item.CreatedAt < end);
        }

        var rows = await (from decision in decisions
                          join item in db.ModerationCases.AsNoTracking() on decision.CaseId equals item.Id
                          join user in db.Users.AsNoTracking() on decision.ActorId equals (int?)user.Id into actors
                          from actor in actors.DefaultIfEmpty()
                          orderby decision.CreatedAt descending, decision.Id descending
                          select new { Decision = decision, item.ContentOwnerId, item.ContentType, item.ContentId, actor.UserName })
            .Skip(request.Offset).Take(request.PageSize + 1).ToListAsync(ct);
        var items = rows.Take(request.PageSize).Select(row =>
        {
            var item = row.Decision;
            return new ModerationAuditItem(Id(item.Id), Id(item.CaseId), row.ContentOwnerId != admin, item.ActorId, row.UserName,
                Label(item.Action), item.Reason, Label(row.ContentType), Id(row.ContentId), item.ContentVersion, Label(item.Source),
                Label(item.PreviousStatus), Label(item.ResultingStatus), Label(item.PreviousVisibility), Label(item.ResultingVisibility), item.CreatedAt);
        }).ToArray();
        return new(items, request.Page, request.PageSize, rows.Count > request.PageSize);
    }

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Label<T>(T value) where T : struct, Enum
        => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
