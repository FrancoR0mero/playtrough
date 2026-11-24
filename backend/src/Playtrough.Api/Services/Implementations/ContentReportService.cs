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

        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));
        var identity = db.ContentReports.AsNoTracking().Where(row => row.ReporterId == reporter
            && row.ContentType == type && row.ContentId == snapshot.Id && row.ContentVersion == version);
        var previous = await identity.Select(row => (long?)row.Id).SingleOrDefaultAsync(ct);
        if (previous.HasValue) return Receipt(previous.Value);

        // Keep only the fields visible when the report was submitted. The receipt contains no evidence.
        var evidence = protection.CreateProtector(EvidencePurpose).Protect(JsonSerializer.Serialize(snapshot));
        var report = new ContentReport
        {
            ReporterId = reporter, ContentOwnerId = snapshot.OwnerId, ContentType = type, ContentId = snapshot.Id,
            ContentVersion = version, Reason = reason, Evidence = evidence, CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        db.ContentReports.Add(report);
        try
        {
            await db.SaveChangesAsync(ct);
            return Receipt(report.Id);
        }
        catch (DbUpdateException error) when (!ct.IsCancellationRequested
            && error.Entries.Count == 1 && error.Entries[0].Entity == report)
        {
            var winner = await identity.Select(row => (long?)row.Id).SingleOrDefaultAsync(ct);
            if (!winner.HasValue) throw;
            return Receipt(winner.Value);
        }
        finally
        {
            db.Entry(report).State = EntityState.Detached;
        }
    }

    private Task<Snapshot?> ContentAsync(int viewer, ReportContentType type, long id, CancellationToken ct) => type switch
    {
        ReportContentType.Review => (from review in db.Reviews.AsNoTracking()
            join author in PrivacyService.VisibleUsers(db, viewer) on review.UserId equals author.Id
            where review.Id == id && !review.HiddenByModeration
            select new Snapshot(review.Id, review.UserId, review.Text, review.Rating, null, null,
                review.CreatedAt, review.EditedAt)).SingleOrDefaultAsync(ct),
        ReportContentType.Comment => (from comment in db.TimelineEntryComments.AsNoTracking()
            join entry in timeline.VisibleTo(viewer) on comment.EntryId equals entry.Id
            join author in PrivacyService.UnblockedUsers(db, viewer) on comment.AuthorId equals author.Id
            where comment.Id == id && !comment.HiddenByModeration
            select new Snapshot(comment.Id, comment.AuthorId, comment.Text, null, null, null,
                comment.CreatedAt, comment.EditedAt)).SingleOrDefaultAsync(ct),
        ReportContentType.Message => (from message in db.GroupMessages.AsNoTracking()
            join memberGroup in groups.MemberGroups(viewer) on message.GroupId equals memberGroup.Id
            join author in PrivacyService.UnblockedUsers(db, viewer) on message.AuthorId equals author.Id
            where message.Id == id && message.RemovedAt == null && !message.HiddenByModeration
            select new Snapshot(message.Id, message.AuthorId, message.Text, null, null, null,
                message.CreatedAt, null)).SingleOrDefaultAsync(ct),
        _ => Task.FromResult<Snapshot?>(null),
    };

    private Task<Snapshot?> ProfileAsync(int viewer, string username, CancellationToken ct)
    {
        var normalized = names.NormalizeName(username);
        return PrivacyService.VisibleUsers(db, viewer)
            .Where(user => user.NormalizedUserName == normalized && user.EmailConfirmed && !user.HiddenByModeration)
            .Select(user => new Snapshot(user.Id, user.Id, user.Bio,
                null, user.UserName, user.AvatarFileName, null, null)).SingleOrDefaultAsync(ct);
    }

    private static ContentReportReceipt Receipt(long id) => new(id.ToString(CultureInfo.InvariantCulture));

    private sealed record Snapshot(long Id, int OwnerId, string? Text, decimal? Rating, string? Username,
        string? AvatarReference, DateTime? CreatedAt, DateTime? EditedAt);
}
