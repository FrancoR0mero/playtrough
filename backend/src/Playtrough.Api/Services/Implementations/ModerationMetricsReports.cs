using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class ModerationMetricsReports(AppDbContext db)
{
    internal async Task<ModerationMetricsReportDto> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var first = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1);
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = await db.Database.BeginTransactionAsync(isolation, ct);

        var cases = db.ModerationCases.AsNoTracking().Where(item => item.CreatedAt >= first && item.CreatedAt < end);
        var caseIds = cases.Select(item => item.Id);
        var decisions = db.ModerationDecisions.AsNoTracking().Where(item => caseIds.Contains(item.CaseId));
        var stateCounts = await cases.GroupBy(item => item.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Status, item => item.Count, ct);

        var automaticHides = decisions.Where(item => item.Source == ModerationCaseSource.Ai && item.Action == ModerationAction.Hide);
        var assistedCases = await cases.CountAsync(item => item.Source == ModerationCaseSource.Ai
            || db.ModerationAnalyses.Any(analysis => analysis.CaseId == item.Id && analysis.Status == ModerationAnalysisStatus.Completed)
            || automaticHides.Any(hide => hide.CaseId == item.Id), ct);

        var closedAppeals = db.ModerationAppeals.AsNoTracking()
            .Where(item => item.ResolvedAt.HasValue && item.Status != ModerationAppealStatus.Pending);
        var restored = decisions.Where(item => item.Source == ModerationCaseSource.Human && item.Action == ModerationAction.Restore);
        var confirmed = decisions.Where(item => item.Source == ModerationCaseSource.Human && item.Action == ModerationAction.ConfirmHide);
        var reversed = automaticHides.Where(hide => restored.Any(item => item.CaseId == hide.CaseId)
            || closedAppeals.Any(item => item.DecisionId == hide.Id && item.Status == ModerationAppealStatus.Accepted));
        var reviewed = automaticHides.Where(hide => reversed.Any(item => item.Id == hide.Id)
            || confirmed.Any(item => item.CaseId == hide.CaseId)
            || closedAppeals.Any(item => item.DecisionId == hide.Id));
        var breakdown = await automaticHides.Select(hide => new
            {
                hide.AutomaticModel, hide.AutomaticPolicyVersionId, hide.AutomaticCategory,
                Reviewed = reviewed.Any(item => item.Id == hide.Id) ? 1 : 0,
                Reversed = reversed.Any(item => item.Id == hide.Id) ? 1 : 0,
            })
            .GroupBy(item => new { item.AutomaticModel, item.AutomaticPolicyVersionId, item.AutomaticCategory })
            .OrderBy(group => group.Key.AutomaticModel).ThenBy(group => group.Key.AutomaticPolicyVersionId)
            .ThenBy(group => group.Key.AutomaticCategory)
            .Select(group => new AutomaticHideBreakdownRow(group.Key.AutomaticModel, group.Key.AutomaticPolicyVersionId,
                group.Key.AutomaticCategory, group.Sum(item => item.Reviewed), group.Sum(item => item.Reversed)))
            .ToArrayAsync(ct);

        var closures = decisions
            .Where(item => item.ResultingStatus == ModerationCaseStatus.Resolved || item.ResultingStatus == ModerationCaseStatus.Dismissed)
            .Select(item => new { item.CaseId, ClosedAt = item.CreatedAt })
            .Concat(closedAppeals
                .Where(item => item.Status == ModerationAppealStatus.Rejected && caseIds.Contains(item.Decision.CaseId))
                .Select(item => new { item.Decision.CaseId, ClosedAt = item.ResolvedAt!.Value }));
        var firstClosures = closures.GroupBy(item => item.CaseId)
            .Select(group => new { CaseId = group.Key, ClosedAt = group.Min(item => item.ClosedAt) });
        var durations = from closure in firstClosures
                        join item in cases on closure.CaseId equals item.Id
                        select new { item.CreatedAt, closure.ClosedAt };

        // SQL reduces the history to one pair of timestamps per closed case.
        var closedCases = 0;
        var totalHours = 0d;
        await foreach (var item in durations.AsAsyncEnumerable().WithCancellation(ct))
        {
            totalHours += (item.ClosedAt - item.CreatedAt).TotalHours;
            closedCases++;
        }
        await snapshot.CommitAsync(ct);

        var states = Enum.GetValues<ModerationCaseStatus>()
            .Select(status => new ModerationStatusCount(JsonNamingPolicy.CamelCase.ConvertName(status.ToString()),
                stateCounts.GetValueOrDefault(status))).ToArray();
        return new(from, to, states.Sum(state => state.Count), states, closedCases,
            closedCases == 0 ? null : totalHours / closedCases, assistedCases,
            breakdown.Sum(row => row.Reviewed), breakdown.Sum(row => row.Reversed), breakdown);
    }
}
