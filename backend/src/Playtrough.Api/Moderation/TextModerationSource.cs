using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Moderation;

internal sealed record TextModerationSource(Guid? Revision, ContentReportSnapshot Snapshot)
{
    internal static Task<TextModerationSource?> ReadAsync(AppDbContext db, ReportContentType type, long id, CancellationToken ct)
        => type switch
        {
            ReportContentType.Review => db.Reviews.AsNoTracking().Where(review => review.Id == id && !review.HiddenByModeration)
                .Select(review => new TextModerationSource(review.ModerationRevision, new ContentReportSnapshot(review.Id,
                    review.UserId, review.Text, review.Rating, null, null, review.CreatedAt, review.EditedAt)))
                .SingleOrDefaultAsync(ct),
            ReportContentType.Comment => db.TimelineEntryComments.AsNoTracking().Where(comment => comment.Id == id && !comment.HiddenByModeration)
                .Select(comment => new TextModerationSource(comment.ModerationRevision, new ContentReportSnapshot(comment.Id,
                    comment.AuthorId, comment.Text, null, null, null, comment.CreatedAt, comment.EditedAt)))
                .SingleOrDefaultAsync(ct),
            _ => Task.FromResult<TextModerationSource?>(null),
        };

    internal static IQueryable<ModerationAnalysis> ForCurrentRevision(AppDbContext db,
        IQueryable<ModerationAnalysis> jobs, ModerationAnalysis job)
    {
        // Parameterize the revision. MySQL can give GUID columns in different tables different collations.
        var id = job.ContentId;
        var revision = job.Revision;
        return job.ContentType switch
        {
            ReportContentType.Review => jobs.Where(_ => db.Reviews.Any(review => review.Id == id
                && review.ModerationRevision == revision && !review.HiddenByModeration)),
            ReportContentType.Comment => jobs.Where(_ => db.TimelineEntryComments.Any(comment => comment.Id == id
                && comment.ModerationRevision == revision && !comment.HiddenByModeration)),
            _ => jobs.Where(_ => false),
        };
    }

    internal static string HashText(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal static Task<int> MarkSupersededAsync(IQueryable<ModerationAnalysis> owned, DateTime now, CancellationToken ct)
        => owned.Where(item => item.LeaseUntil > now)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, ModerationAnalysisStatus.Superseded)
                .SetProperty(item => item.FinishedAt, now).SetProperty(item => item.LeaseId, (Guid?)null)
                .SetProperty(item => item.LeaseUntil, (DateTime?)null), ct);

    internal bool Matches(ModerationAnalysis item) => Revision == item.Revision && Snapshot.Text is { } text
        && HashText(text) == item.ContentHash && Snapshot.GetVersion() == item.ContentVersion;
}
