using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Events;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class ModerationAppeals(AppDbContext db, TimeProvider clock)
{
    internal async Task<ModerationPage<AccountModerationItem>> ListAsync(int owner, ModerationPageRequest request, CancellationToken ct)
    {
        var rows = await (from decision in HidesFor(owner)
            join @case in db.ModerationCases.AsNoTracking() on decision.CaseId equals @case.Id
            orderby decision.CreatedAt descending, decision.Id descending
            select new
            {
                decision.Id, @case.ContentType, decision.Source, decision.CreatedAt,
                Restored = db.ModerationDecisions.Any(item => item.CaseId == decision.CaseId && item.Action == ModerationAction.Restore),
            }).Skip(request.Offset).Take(request.PageSize + 1).ToListAsync(ct);
        if (rows.Count == 0) return new([], request.Page, request.PageSize, false);
        var currentPage = rows.Take(request.PageSize).ToArray();
        var decisionIds = currentPage.Select(row => row.Id).ToArray();
        var appeals = await db.ModerationAppeals.AsNoTracking().Where(item => item.OwnerId == owner && decisionIds.Contains(item.DecisionId))
            .ToDictionaryAsync(item => item.DecisionId, ct);
        var items = currentPage.Select(row =>
        {
            var appeal = appeals.GetValueOrDefault(row.Id);
            var restored = row.Restored || appeal?.Status == ModerationAppealStatus.Accepted;
            return new AccountModerationItem(row.Id.ToString(CultureInfo.InvariantCulture), row.ContentType.ToString().ToLowerInvariant(),
                row.Source.ToString().ToLowerInvariant(), row.CreatedAt,
                row.Source == ModerationCaseSource.Ai ? "La moderación automática detectó una posible infracción de las normas de la comunidad."
                    : "Moderación ocultó este contenido en aplicación de las normas de la comunidad.",
                !restored && appeal is null, restored, appeal is null ? null : Summary(appeal));
        }).ToArray();
        return new(items, request.Page, request.PageSize, rows.Count > request.PageSize);
    }

    internal async Task<(ModerationAppealSummary? Appeal, bool Exists)> SubmitAsync(int owner, long decisionId, string reason, CancellationToken ct)
    {
        var caseId = await HidesFor(owner).Where(item => item.Id == decisionId)
            .Select(item => (long?)item.CaseId).SingleOrDefaultAsync(ct);
        if (caseId is null) return (null, false);

        return await db.Database.CreateExecutionStrategy().ExecuteAsync<(ModerationAppealSummary?, bool)>(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var cases = db.ModerationCases.Where(item => item.Id == caseId && item.ContentOwnerId == owner);
            // Lock the case before reading the decision history, in the same order as restoration.
            var nextToken = Guid.NewGuid();
            var changed = await cases.ExecuteUpdateAsync(set => set.SetProperty(item => item.ConcurrencyToken, nextToken), token);
            if (changed == 0) return (null, false);
            if (!await ModerationResolution.CanRestoreAsync(db, caseId.Value, token)
                || await db.ModerationAppeals.AnyAsync(item => item.DecisionId == decisionId, token))
                return (null, true);

            var appeal = new ModerationAppeal { DecisionId = decisionId, OwnerId = owner, Reason = reason, CreatedAt = clock.GetUtcNow().UtcDateTime };
            db.ModerationAppeals.Add(appeal);
            try
            {
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return (Summary(appeal), true);
            }
            finally { db.Entry(appeal).State = EntityState.Detached; }
        }, ct);
    }

    internal static IQueryable<ModerationAppeal> PendingFor(AppDbContext db, long caseId)
        => db.ModerationAppeals.AsNoTracking().Where(item => item.Decision.CaseId == caseId && item.Status == ModerationAppealStatus.Pending);

    internal static async Task<OutboxMessage> CloseAsync(AppDbContext db, ModerationAppeal appeal,
        int actor, bool accepted, string reason, DateTime now, CancellationToken ct)
    {
        var status = accepted ? ModerationAppealStatus.Accepted : ModerationAppealStatus.Rejected;
        await db.ModerationAppeals.Where(item => item.Id == appeal.Id).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, status).SetProperty(item => item.ResolvedAt, now)
            .SetProperty(item => item.ResolverId, actor).SetProperty(item => item.ResolutionReason, reason), ct);
        return OutboxEvents.Enqueue(db, appeal.Id, new ModerationAppealResolved(appeal.OwnerId), now);
    }

    internal static ModerationAppealSummary Summary(ModerationAppeal item)
        => new(item.Status.ToString().ToLowerInvariant(), item.Reason, item.CreatedAt, item.ResolvedAt);

    private IQueryable<ModerationDecision> HidesFor(int owner)
        => db.ModerationDecisions.AsNoTracking().Where(item => item.Action == ModerationAction.Hide
            && item.ResultingVisibility == ModerationContentState.HiddenByModeration
            && db.ModerationCases.Any(@case => @case.Id == item.CaseId && @case.ContentOwnerId == owner));
}
