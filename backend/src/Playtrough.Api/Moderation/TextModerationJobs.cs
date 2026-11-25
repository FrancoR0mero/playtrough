using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Moderation;

public sealed class TextModerationJobs(AppDbContext db, IOptions<TextModerationOptions> options, TimeProvider clock)
{
    internal async Task EnqueueAsync(ReportContentType type, long id, CancellationToken ct)
    {
        if (!options.Value.Enabled) return;
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Moderation analysis must be enqueued inside the content transaction.");
        var policy = await TextModerationPolicies.NewestFirst(db).Select(item => new { item.Id, item.AnalysisEnabled }).FirstAsync(ct);
        if (!policy.AnalysisEnabled) return;
        // Read the stored values to use the same timestamp and decimal precision as reports and the worker.
        var source = await TextModerationSource.ReadAsync(db, type, id, ct);
        if (source?.Revision is not { } revision || string.IsNullOrWhiteSpace(source.Snapshot.Text)) return;
        if (await db.ModerationAnalyses.AnyAsync(item => item.ContentType == type && item.ContentId == id
                && item.Revision == revision && item.PolicyVersionId == policy.Id, ct))
            return;

        var now = clock.GetUtcNow().UtcDateTime;
        var job = new ModerationAnalysis
        {
            ContentType = type, ContentId = id, Revision = revision, RequestedModel = options.Value.Model,
            ContentVersion = source.Snapshot.GetVersion(), ContentHash = TextModerationSource.HashText(source.Snapshot.Text),
            CreatedAt = now, NextAttemptAt = now, PolicyVersionId = policy.Id,
        };
        db.ModerationAnalyses.Add(job);
        try { await db.SaveChangesAsync(ct); }
        finally { db.Entry(job).State = EntityState.Detached; }
    }
}
