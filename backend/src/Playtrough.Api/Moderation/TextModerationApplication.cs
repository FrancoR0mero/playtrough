using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Moderation;

internal sealed class TextModerationApplication(AppDbContext db, IDataProtectionProvider protection,
    ContentModerationVisibility visibility, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal async Task CompleteAsync(ModerationAnalysis job, Guid lease, TextModerationSource source,
        TextModerationResult result, CancellationToken ct)
    {
        var owned = db.ModerationAnalyses.Where(item => item.Id == job.Id && item.LeaseId == lease);
        var policy = await db.ModerationPolicyVersions.AsNoTracking().SingleAsync(item => item.Id == job.PolicyVersionId, ct);
        ModerationRecommendation recommendation;
        try { recommendation = TextModerationPolicy.Evaluate(policy, result); }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            var now = Now();
            await owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, ModerationAnalysisStatus.Failed)
                .SetProperty(item => item.LastFailure, "InvalidPolicy").SetProperty(item => item.FinishedAt, now)
                .SetProperty(item => item.LeaseId, (Guid?)null).SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);
            return;
        }

        var payload = JsonSerializer.Serialize(result, Json);
        if (recommendation == ModerationRecommendation.Allow)
        {
            if (await FinishAsync(TextModerationSource.ForCurrentRevision(db, owned, job), recommendation, result.Model, payload, null, ct) == 0)
                await SupersedeAsync(owned, ct);
            return;
        }

        var cases = db.ModerationCases.Where(item => item.ContentType == job.ContentType
            && item.ContentId == job.ContentId && item.ContentVersion == job.ContentVersion);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var applied = await db.Database.CreateExecutionStrategy().ExecuteAsync(
                    token => ApplyCaseAsync(owned, cases, job, source, recommendation, result.Model, payload, token), ct);
                if (!applied) await SupersedeAsync(owned, ct);
                return;
            }
            catch (DbUpdateException) when (attempt == 0 && !ct.IsCancellationRequested)
            {
                if (!await cases.AnyAsync(ct)) throw;
                // The human reporter may have inserted the same version while this worker was starting its case.
            }
        }
    }

    private async Task<bool> ApplyCaseAsync(IQueryable<ModerationAnalysis> owned, IQueryable<ModerationCase> cases,
        ModerationAnalysis job, TextModerationSource source, ModerationRecommendation recommendation, string model, string payload, CancellationToken ct)
    {
        await using var transaction = db.Database.ProviderName == "MySql.EntityFrameworkCore"
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
            : await db.Database.BeginTransactionAsync(ct);
        await owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.LeaseUntil, item => item.LeaseUntil), ct);
        if (!await owned.AnyAsync(ct)) return false;

        // Match the human resolution lock order: case before content.
        await cases.ExecuteUpdateAsync(set => set.SetProperty(item => item.Priority, item => item.Priority), ct);
        var @case = await cases.SingleOrDefaultAsync(ct);
        ModerationDecision? decision = null;
        OutboxMessage? notice = null;
        var now = Now();
        try
        {
            if (@case is null)
            {
                @case = new ModerationCase
                {
                    ContentType = job.ContentType, ContentId = job.ContentId, ContentVersion = job.ContentVersion,
                    ContentOwnerId = source.Snapshot.OwnerId, Source = ModerationCaseSource.Ai, CreatedAt = now,
                };
                db.ModerationCases.Add(@case);
                await db.SaveChangesAsync(ct);
            }

            var hide = recommendation == ModerationRecommendation.Hide && @case.Status == ModerationCaseStatus.Open
                && @case.AssignedModeratorId is null
                && !await db.ModerationDecisions.AnyAsync(item => item.CaseId == @case.Id, ct);
            var change = await visibility.ApplyAsync(job.ContentType, job.ContentId, hide ? true : null,
                job.ContentVersion, ct, job.Revision);
            if (change.Result is ModerationVisibilityResult.Missing or ModerationVisibilityResult.VersionChanged) return false;

            if (@case.AnalysisEvidence is null && (@case.EvidenceExpiresAt is null || @case.EvidenceExpiresAt > now)
                && !await db.ContentReports.AnyAsync(item => item.CaseId == @case.Id && item.Evidence != null, ct))
                @case.AnalysisEvidence = protection.CreateProtector(ContentReportService.EvidencePurpose)
                    .Protect(JsonSerializer.Serialize(source.Snapshot));

            if (hide && change.Result == ModerationVisibilityResult.Changed)
            {
                @case.Priority = ModerationPriority.High;
                @case.ConcurrencyToken = Guid.NewGuid();
                decision = new ModerationDecision
                {
                    CaseId = @case.Id, Action = ModerationAction.Hide, CreatedAt = now, Source = ModerationCaseSource.Ai,
                    Reason = "Ocultación automática según el umbral de la política de moderación.",
                    ContentVersion = job.ContentVersion, PreviousStatus = @case.Status, ResultingStatus = @case.Status,
                    PreviousVisibility = change.Before, ResultingVisibility = change.After,
                };
                db.ModerationDecisions.Add(decision);
                notice = OutboxEvents.Enqueue(db, @case.Id, new ModerationDecisionApplied(@case.ContentOwnerId), now);
            }

            await db.SaveChangesAsync(ct);
            if (await FinishAsync(owned, recommendation, model, payload, @case.Id, ct) == 0) return false;
            await transaction.CommitAsync(ct);
            return true;
        }
        finally
        {
            if (@case is not null) db.Entry(@case).State = EntityState.Detached;
            if (decision is not null) db.Entry(decision).State = EntityState.Detached;
            if (notice is not null) db.Entry(notice).State = EntityState.Detached;
        }
    }

    private Task<int> FinishAsync(IQueryable<ModerationAnalysis> owned, ModerationRecommendation recommendation,
        string model, string payload, long? caseId, CancellationToken ct)
        => owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, ModerationAnalysisStatus.Completed)
            .SetProperty(item => item.Recommendation, recommendation).SetProperty(item => item.CaseId, caseId)
            .SetProperty(item => item.Model, model).SetProperty(item => item.ResultJson, payload)
            .SetProperty(item => item.FinishedAt, Now()).SetProperty(item => item.LeaseId, (Guid?)null)
            .SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);

    private Task<int> SupersedeAsync(IQueryable<ModerationAnalysis> owned, CancellationToken ct)
        => owned.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, ModerationAnalysisStatus.Superseded)
            .SetProperty(item => item.FinishedAt, Now()).SetProperty(item => item.LeaseId, (Guid?)null)
            .SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
