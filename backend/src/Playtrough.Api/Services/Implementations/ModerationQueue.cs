using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Playtrough.Api.Moderation;

namespace Playtrough.Api.Services.Implementations;

public sealed class ModerationQueue(AppDbContext db, IDataProtectionProvider protection, ILogger<ModerationQueue> logger, TimeProvider clock)
{
    private static readonly JsonSerializerOptions AnalysisJson = new(JsonSerializerDefaults.Web);

    internal async Task<ModerationPage<ModerationCaseSummary>> ListAsync(int moderator, ModerationCaseListRequest request, CancellationToken ct)
    {
        var cases = CasesFor(moderator);
        var pending = db.ModerationAppeals.Where(item => item.Status == ModerationAppealStatus.Pending)
            .Select(item => item.Decision.CaseId);
        cases = request.Status is { } status
            ? cases.Where(item => item.Status == status)
            : cases.Where(item => item.Status == ModerationCaseStatus.Open || item.Status == ModerationCaseStatus.InReview
                || pending.Contains(item.Id));
        if (request.AppealsOnly) cases = cases.Where(item => pending.Contains(item.Id));
        if (request.ContentType is { } type) cases = cases.Where(item => item.ContentType == type);
        if (request.Source is { } source) cases = cases.Where(item => item.Source == source);
        if (request.Priority is { } priority) cases = cases.Where(item => item.Priority == priority);
        var rows = await Summaries(cases.OrderByDescending(item => pending.Contains(item.Id))
            .ThenByDescending(item => item.Priority).ThenBy(item => item.CreatedAt).ThenBy(item => item.Id)
            .Skip(request.Offset).Take(request.PageSize + 1)).ToListAsync(ct);
        return Page(rows, request, Summary);
    }

    internal async Task<ModerationCaseDetail?> DetailAsync(int moderator, long id, ModerationPageRequest request, CancellationToken ct)
    {
        var row = await Summaries(CasesFor(moderator).Where(item => item.Id == id)).SingleOrDefaultAsync(ct);
        if (row is null) return null;

        var reports = db.ContentReports.AsNoTracking().Where(item => item.CaseId == id);
        var rows = await reports.OrderBy(item => item.Id).Skip(request.Offset).Take(request.PageSize + 1)
            .Select(item => new ReportRow(item.Id, item.ReporterId, item.Reason, item.CreatedAt)).ToListAsync(ct);
        // All reports of one version share a snapshot. Decrypt one stored copy only for an authorized detail request.
        var expired = row.Case.EvidenceExpiresAt is { } expiry && expiry <= clock.GetUtcNow().UtcDateTime;
        var protectedEvidence = expired ? null : await reports.Where(item => item.Evidence != null)
            .OrderBy(item => item.Id).Select(item => item.Evidence).FirstOrDefaultAsync(ct);
        protectedEvidence ??= expired ? null : row.Case.AnalysisEvidence;
        var evidence = protectedEvidence is null ? null : ReadEvidence(id, protectedEvidence);
        var automaticHide = await ModerationResolution.HasAutomaticHideAsync(db, id, ct);
        var canRestore = row.Case.AssignedModeratorId == moderator &&
            (row.Case.Status == ModerationCaseStatus.InReview && automaticHide ||
             row.Case.Status == ModerationCaseStatus.Resolved && await ModerationResolution.CanRestoreAsync(db, id, ct));
        var analysis = await ReadAnalysisAsync(row.Case, ct);
        var appeal = await db.ModerationAppeals.AsNoTracking().SingleOrDefaultAsync(item => item.Decision.CaseId == id, ct);
        return new(Summary(row), row.Case.ContentOwnerId, Page(rows, request, item =>
            new ModerationReportSummary(TextId(item.Id), item.ReporterId, item.Reason.ToString().ToLowerInvariant(), item.CreatedAt)),
            evidence, expired, canRestore, analysis, automaticHide, appeal is null ? null : ModerationAppeals.Summary(appeal));
    }

    internal async Task<(ModerationCaseClaim? Claim, bool Exists)> ClaimAsync(int moderator, long id, Guid expectedToken, CancellationToken ct)
    {
        var eligible = CasesFor(moderator).Where(item => item.Id == id);
        var token = Guid.NewGuid();
        var changed = await eligible.Where(item => item.Status == ModerationCaseStatus.Open && item.AssignedModeratorId == null
                && item.ConcurrencyToken == expectedToken)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, ModerationCaseStatus.InReview)
                .SetProperty(item => item.AssignedModeratorId, moderator).SetProperty(item => item.ConcurrencyToken, token), ct);
        if (changed == 1) return (new(TextId(id), StatusName(ModerationCaseStatus.InReview), moderator, token), true);
        return (null, await eligible.AnyAsync(ct));
    }

    private IQueryable<ModerationCase> CasesFor(int moderator)
        => db.ModerationCases.AsNoTracking().Where(item => item.ContentOwnerId != moderator);

    private IQueryable<CaseRow> Summaries(IQueryable<ModerationCase> cases)
        => cases.Select(item => new CaseRow(item, item.Reports.Count, db.ModerationAppeals.Any(appeal =>
            appeal.Decision.CaseId == item.Id && appeal.Status == ModerationAppealStatus.Pending)));

    private static ModerationCaseSummary Summary(CaseRow row)
    {
        var item = row.Case;
        return new(TextId(item.Id), item.ContentType.ToString().ToLowerInvariant(), TextId(item.ContentId), item.ContentVersion,
            StatusName(item.Status), item.Priority.ToString().ToLowerInvariant(), item.Source.ToString().ToLowerInvariant(),
            item.CreatedAt, item.AssignedModeratorId, item.ConcurrencyToken, row.ReportCount, row.HasPendingAppeal);
    }

    private async Task<ModerationCaseAnalysis?> ReadAnalysisAsync(ModerationCase item, CancellationToken ct)
    {
        var job = await db.ModerationAnalyses.AsNoTracking().Where(analysis => analysis.CaseId == item.Id ||
                analysis.ContentType == item.ContentType && analysis.ContentId == item.ContentId && analysis.ContentVersion == item.ContentVersion)
            .OrderByDescending(analysis => analysis.PolicyVersionId).ThenByDescending(analysis => analysis.Id)
            .FirstOrDefaultAsync(ct);
        if (job is null) return null;
        TextModerationResult? result = null;
        try
        {
            if (job.ResultJson is not null) result = JsonSerializer.Deserialize<TextModerationResult>(job.ResultJson, AnalysisJson);
        }
        catch (JsonException)
        {
            logger.LogWarning("Invalid stored text moderation result for analysis {AnalysisId}.", job.Id);
        }
        var signals = result?.Categories.OrderByDescending(signal => signal.Value.Score).ThenBy(signal => signal.Key)
            .Select(signal => new ModerationCaseSignal(signal.Key, signal.Value.Flagged, signal.Value.Score)).ToArray() ?? [];
        return new(JsonNamingPolicy.CamelCase.ConvertName(job.Status.ToString()), job.PolicyVersionId,
            job.Model ?? job.RequestedModel, job.Recommendation?.ToString().ToLowerInvariant(), result?.Flagged, signals);
    }

    private ModerationEvidence? ReadEvidence(long id, string payload)
    {
        try
        {
            var plain = protection.CreateProtector(ContentReportService.EvidencePurpose).Unprotect(payload);
            var snapshot = JsonSerializer.Deserialize<ContentReportSnapshot>(plain);
            return snapshot is null ? null : new(snapshot.Text, snapshot.Rating, snapshot.Username, snapshot.AvatarReference,
                snapshot.CreatedAt, snapshot.EditedAt);
        }
        catch (Exception error) when (error is CryptographicException or JsonException)
        {
            logger.LogWarning("Stored moderation evidence could not be read for case {CaseId}.", id);
            return null;
        }
    }

    private static ModerationPage<T> Page<TRow, T>(List<TRow> rows, ModerationPageRequest request, Func<TRow, T> map)
        => new(rows.Take(request.PageSize).Select(map).ToArray(), request.Page, request.PageSize, rows.Count > request.PageSize);

    private static string TextId(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static string StatusName(ModerationCaseStatus status)
        => status == ModerationCaseStatus.InReview ? "inReview" : status.ToString().ToLowerInvariant();

    private sealed record CaseRow(ModerationCase Case, int ReportCount, bool HasPendingAppeal);
    private sealed record ReportRow(long Id, int ReporterId, ReportReason Reason, DateTime CreatedAt);
}
