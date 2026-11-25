using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class ContentReportService(AppDbContext db, TimelineEntryAccess timeline, GroupAccess groups,
    ILookupNormalizer names, IDataProtectionProvider protection, TimeProvider clock)
{
    internal const string EvidencePurpose = "Playtrough.ContentReports.Evidence.v1";

    internal async Task<ContentReportReceipt?> ReportAsync(int reporter, ReportContentType type, string target,
        ReportReason reason, CancellationToken ct)
    {
        var snapshot = type == ReportContentType.Profile
            ? await ProfileAsync(reporter, target, ct)
            : long.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? await ContentAsync(reporter, type, id, ct) : null;
        if (snapshot is null || snapshot.OwnerId == reporter) return null;

        var version = snapshot.GetVersion();
        var identity = db.ContentReports.AsNoTracking().Where(row => row.ReporterId == reporter
            && row.ContentType == type && row.ContentId == snapshot.Id && row.ContentVersion == version);
        var cases = db.ModerationCases.AsNoTracking().Where(item => item.ContentType == type
            && item.ContentId == snapshot.Id && item.ContentVersion == version);
        var priority = reason is ReportReason.Harassment or ReportReason.Hate ? ModerationPriority.High : ModerationPriority.Normal;
        var evidence = protection.CreateProtector(EvidencePurpose).Protect(JsonSerializer.Serialize(snapshot));
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            for (var attempt = 0; ; attempt++)
            {
                var previous = await identity.Select(row => (long?)row.Id).SingleOrDefaultAsync(token);
                if (previous.HasValue) return Receipt(previous.Value);
                var caseId = await cases.Select(item => (long?)item.Id).SingleOrDefaultAsync(token);
                var report = new ContentReport
                {
                    ReporterId = reporter, ContentOwnerId = snapshot.OwnerId, ContentType = type, ContentId = snapshot.Id,
                    ContentVersion = version, Reason = reason, Evidence = evidence, CreatedAt = now, CaseId = caseId.GetValueOrDefault(),
                    Case = caseId.HasValue ? null : new ModerationCase
                    {
                        ContentOwnerId = snapshot.OwnerId, ContentType = type, ContentId = snapshot.Id,
                        ContentVersion = version, Priority = priority, CreatedAt = now, Source = ModerationCaseSource.Human,
                    },
                };
                try
                {
                    return await RecordAsync(report, priority, token);
                }
                catch (DbUpdateException) when (!token.IsCancellationRequested)
                {
                    // Recover only if a concurrent request created this report or first opened its case.
                    var winner = await identity.Select(row => (long?)row.Id).SingleOrDefaultAsync(token);
                    if (winner.HasValue) return Receipt(winner.Value);
                    if (attempt > 0 || caseId.HasValue || !await cases.AnyAsync(token)) throw;
                }
            }
        }, ct);
    }

    private async Task<ContentReportReceipt> RecordAsync(ContentReport report, ModerationPriority priority, CancellationToken ct)
    {
        var newCase = report.Case;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Serialize report inserts and case resolution before an insert can allocate a report ID.
            if (newCase is null)
                await db.ModerationCases.Where(item => item.Id == report.CaseId).ExecuteUpdateAsync(setters =>
                    setters.SetProperty(item => item.Priority, item => priority == ModerationPriority.High
                        && (item.Status == ModerationCaseStatus.Open || item.Status == ModerationCaseStatus.InReview)
                        ? ModerationPriority.High : item.Priority), ct);

            if (newCase is null && await db.ModerationCases.AnyAsync(item => item.Id == report.CaseId
                    && (item.AnalysisEvidence != null || item.EvidenceExpiresAt <= clock.GetUtcNow().UtcDateTime), ct))
                report.Evidence = null;

            db.ContentReports.Add(report);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Receipt(report.Id);
        }
        finally
        {
            db.Entry(report).State = EntityState.Detached;
            if (newCase is not null) db.Entry(newCase).State = EntityState.Detached;
        }
    }

    private Task<ContentReportSnapshot?> ContentAsync(int viewer, ReportContentType type, long id, CancellationToken ct) => type switch
    {
        ReportContentType.Review => (from review in db.Reviews.AsNoTracking()
            join author in PrivacyService.VisibleUsers(db, viewer) on review.UserId equals author.Id
            where review.Id == id && !review.HiddenByModeration
            select new ContentReportSnapshot(review.Id, review.UserId, review.Text, review.Rating, null, null,
                review.CreatedAt, review.EditedAt)).SingleOrDefaultAsync(ct),
        ReportContentType.Comment => (from comment in db.TimelineEntryComments.AsNoTracking()
            join entry in timeline.VisibleTo(viewer) on comment.EntryId equals entry.Id
            join author in PrivacyService.UnblockedUsers(db, viewer) on comment.AuthorId equals author.Id
            where comment.Id == id && !comment.HiddenByModeration
            select new ContentReportSnapshot(comment.Id, comment.AuthorId, comment.Text, null, null, null,
                comment.CreatedAt, comment.EditedAt)).SingleOrDefaultAsync(ct),
        ReportContentType.Message => (from message in db.GroupMessages.AsNoTracking()
            join memberGroup in groups.MemberGroups(viewer) on message.GroupId equals memberGroup.Id
            join author in PrivacyService.UnblockedUsers(db, viewer) on message.AuthorId equals author.Id
            where message.Id == id && message.RemovedAt == null && !message.HiddenByModeration
            select new ContentReportSnapshot(message.Id, message.AuthorId, message.Text, null, null, null,
                message.CreatedAt, null)).SingleOrDefaultAsync(ct),
        _ => Task.FromResult<ContentReportSnapshot?>(null),
    };

    private Task<ContentReportSnapshot?> ProfileAsync(int viewer, string username, CancellationToken ct)
    {
        var normalized = names.NormalizeName(username);
        return PrivacyService.VisibleUsers(db, viewer)
            .Where(user => user.NormalizedUserName == normalized && user.EmailConfirmed && !user.HiddenByModeration)
            .Select(user => new ContentReportSnapshot(user.Id, user.Id, user.Bio,
                null, user.UserName, user.AvatarFileName, null, null)).SingleOrDefaultAsync(ct);
    }

    private static ContentReportReceipt Receipt(long id) => new(id.ToString(CultureInfo.InvariantCulture));
}

internal sealed record ContentReportSnapshot(long Id, int OwnerId, string? Text, decimal? Rating, string? Username,
    string? AvatarReference, DateTime? CreatedAt, DateTime? EditedAt)
{
    internal string GetVersion() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
}
