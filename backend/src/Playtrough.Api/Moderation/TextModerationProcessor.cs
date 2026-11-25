using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Moderation;

internal sealed class TextModerationProcessor(AppDbContext db, ITextModerationProvider provider,
    IOptions<TextModerationOptions> options, TimeProvider clock)
{
    internal const int MaxAttempts = 5;
    internal static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(1);
    private static readonly JsonSerializerOptions ResultJson = new(JsonSerializerDefaults.Web);

    internal async Task ProcessBatchAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return;
        var ids = await Due(Now()).OrderBy(item => item.NextAttemptAt).ThenBy(item => item.Id)
            .Select(item => item.Id).Take(20).ToArrayAsync(ct);
        foreach (var id in ids)
            await ProcessAsync(id, ct);
    }

    private async Task ProcessAsync(long id, CancellationToken ct)
    {
        var now = Now();
        var due = Due(now).Where(item => item.Id == id);
        await due.Where(item => item.Attempts >= MaxAttempts).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, ModerationAnalysisStatus.Failed)
            .SetProperty(item => item.LastFailure, "LeaseExpired")
            .SetProperty(item => item.FinishedAt, now)
            .SetProperty(item => item.LeaseId, (Guid?)null)
            .SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);

        var lease = Guid.NewGuid();
        var until = now.Add(LeaseDuration);
        if (await due.Where(item => item.Attempts < MaxAttempts).ExecuteUpdateAsync(set => set
                .SetProperty(item => item.Status, ModerationAnalysisStatus.Processing)
                .SetProperty(item => item.Attempts, item => item.Attempts + 1)
                .SetProperty(item => item.TotalAttempts, item => item.TotalAttempts + 1)
                .SetProperty(item => item.LeaseId, lease)
                .SetProperty(item => item.LeaseUntil, until), ct) != 1)
            return;

        var owned = db.ModerationAnalyses.Where(item => item.Id == id && item.LeaseId == lease);
        var job = await owned.AsNoTracking().SingleOrDefaultAsync(ct);
        if (job is null) return;
        var source = await TextModerationSource.ReadAsync(db, job.ContentType, job.ContentId, ct);
        if (source is null || !source.Matches(job))
        {
            await SupersedeAsync(owned, Now(), ct);
            return;
        }

        TextModerationResult? result = null;
        TextModerationException? failure = null;
        // No content transaction is held across calls to the provider.
        try { result = await provider.AnalyzeAsync(source.Snapshot.Text!, ct, job.RequestedModel); }
        catch (TextModerationException error) { failure = error; }

        var current = await TextModerationSource.ReadAsync(db, job.ContentType, job.ContentId, ct);
        now = Now();
        if (current is null || !current.Matches(job))
        {
            await SupersedeAsync(owned, now, ct);
            return;
        }

        var retry = failure is not null && job.Attempts < MaxAttempts && failure.Failure is
            TextModerationFailure.RateLimited or TextModerationFailure.Timeout or TextModerationFailure.Temporary;
        var status = failure is null ? ModerationAnalysisStatus.Completed
            : retry ? ModerationAnalysisStatus.RetryScheduled : ModerationAnalysisStatus.Failed;
        var next = retry ? now.Add(Backoff(job.Attempts, failure!.RetryAfter)) : now;
        DateTime? finished = retry ? null : now;
        var errors = failure?.Failure.ToString() ?? job.LastFailure;
        var model = result?.Model;
        var payload = result is null ? null : JsonSerializer.Serialize(result, ResultJson);
        var currentLease = TextModerationSource.ForCurrentRevision(db, owned, job);
        var changed = await currentLease.ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, status).SetProperty(item => item.LastFailure, errors)
            .SetProperty(item => item.Model, model).SetProperty(item => item.ResultJson, payload)
            .SetProperty(item => item.FinishedAt, finished).SetProperty(item => item.NextAttemptAt, next)
            .SetProperty(item => item.LeaseId, (Guid?)null).SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);
        if (changed == 0) await SupersedeAsync(owned, now, ct);
    }

    private IQueryable<ModerationAnalysis> Due(DateTime now) => db.ModerationAnalyses
        .Where(item => (item.Status == ModerationAnalysisStatus.Pending || item.Status == ModerationAnalysisStatus.RetryScheduled)
                && item.NextAttemptAt <= now
            || item.Status == ModerationAnalysisStatus.Processing && item.LeaseUntil <= now);

    private static Task<int> SupersedeAsync(IQueryable<ModerationAnalysis> owned, DateTime now, CancellationToken ct)
        => owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, ModerationAnalysisStatus.Superseded)
            .SetProperty(item => item.FinishedAt, now)
            .SetProperty(item => item.LeaseId, (Guid?)null).SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);

    private static TimeSpan Backoff(int attempts, TimeSpan? retryAfter)
    {
        var delay = TimeSpan.FromSeconds(5 * (1 << (attempts - 1)));
        return retryAfter is { } wait && wait > delay ? TimeSpan.FromTicks(Math.Min(wait.Ticks, TimeSpan.TicksPerDay)) : delay;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
