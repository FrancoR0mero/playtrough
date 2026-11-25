using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Moderation;

public sealed class TextModerationOperations(AppDbContext db, TimeProvider clock)
{
    internal async Task<ModerationPage<ModerationAnalysisItem>> ListAsync(ModerationAnalysisRequest request, CancellationToken ct)
    {
        var jobs = db.ModerationAnalyses.AsNoTracking();
        if (request.Status is { } status) jobs = jobs.Where(item => item.Status == status);
        var rows = await jobs.OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
            .Skip(request.Offset).Take(request.PageSize + 1).ToListAsync(ct);
        return new(rows.Take(request.PageSize).Select(item => new ModerationAnalysisItem(
            Id(item.Id), Name(item.ContentType), Id(item.ContentId), item.ContentVersion, Name(item.Status),
            item.Attempts, item.TotalAttempts, item.RequestedModel, item.Model, item.LastFailure, item.CreatedAt,
            item.NextAttemptAt, item.FinishedAt, item.RequeueCount, item.LastRequeuedById, item.LastRequeuedAt,
            item.PolicyVersionId, item.Recommendation is { } recommendation ? Name(recommendation) : null, item.LeaseUntil)).ToArray(),
            request.Page, request.PageSize, rows.Count > request.PageSize);
    }

    internal async Task<string?> RequeueAsync(long id, int admin, CancellationToken ct)
    {
        var jobs = db.ModerationAnalyses.Where(item => item.Id == id);
        var job = await jobs.AsNoTracking().SingleOrDefaultAsync(ct);
        if (job is null) return "moderation_analysis_not_found";
        if (job.Status != ModerationAnalysisStatus.Failed) return "moderation_analysis_not_failed";
        var source = await TextModerationSource.ReadAsync(db, job.ContentType, job.ContentId, ct);
        if (source is null || !source.Matches(job)) return "moderation_analysis_stale";

        var now = clock.GetUtcNow().UtcDateTime;
        var current = TextModerationSource.ForCurrentRevision(db, jobs, job);
        var changed = await current.Where(item => item.Status == ModerationAnalysisStatus.Failed && item.RequeueCount == job.RequeueCount)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, ModerationAnalysisStatus.Pending)
                .SetProperty(item => item.Attempts, 0).SetProperty(item => item.NextAttemptAt, now)
                .SetProperty(item => item.FinishedAt, (DateTime?)null).SetProperty(item => item.RequeueCount, item => item.RequeueCount + 1)
                .SetProperty(item => item.LastRequeuedById, admin).SetProperty(item => item.LastRequeuedAt, now), ct);
        if (changed == 1) return null;
        return await current.AnyAsync(ct) ? "moderation_analysis_not_failed" : "moderation_analysis_stale";
    }

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Name<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
