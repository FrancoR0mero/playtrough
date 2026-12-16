using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Moderation;

public sealed class TextModerationPolicies(AppDbContext db, IOptions<TextModerationOptions> options, TimeProvider clock)
{
    internal static IOrderedQueryable<ModerationPolicyVersion> NewestFirst(AppDbContext db)
        => db.ModerationPolicyVersions.AsNoTracking().OrderByDescending(item => item.Id);

    internal static async Task<bool> AnalysisEnabledAsync(AppDbContext db, CancellationToken ct)
        => await NewestFirst(db).Select(item => item.AnalysisEnabled).FirstAsync(ct);

    internal async Task<ModerationPolicySettings> CurrentAsync(CancellationToken ct)
        => new(options.Value.Enabled, Describe(await NewestFirst(db).FirstAsync(ct)));

    internal async Task<ModerationPage<ModerationPolicySnapshot>> HistoryAsync(ModerationPageRequest request, CancellationToken ct)
    {
        var rows = await NewestFirst(db).Skip(request.Offset).Take(request.PageSize + 1).ToListAsync(ct);
        return new(rows.Take(request.PageSize).Select(Describe).ToArray(), request.Page, request.PageSize, rows.Count > request.PageSize);
    }

    internal async Task<ModerationPolicySettings?> PublishAsync(int actor, UpdateModerationPolicy request,
        IReadOnlyDictionary<string, TextModerationPolicy.CategoryThreshold> thresholds, CancellationToken ct)
    {
        var currentId = await NewestFirst(db).Select(item => item.Id).FirstAsync(ct);
        if (currentId != request.ExpectedVersionId) return null;
        var successor = new ModerationPolicyVersion
        {
            PreviousVersionId = currentId, CreatedAt = clock.GetUtcNow().UtcDateTime, CreatedById = actor,
            AnalysisEnabled = request.AnalysisEnabled!.Value, FlaggedForReview = request.FlaggedForReview!.Value,
            AutomaticHideEnabled = request.AutomaticHideEnabled!.Value, RulesJson = TextModerationPolicy.WriteRules(thresholds),
        };
        db.ModerationPolicyVersions.Add(successor);
        try
        {
            await db.SaveChangesAsync(ct);
            return new(options.Value.Enabled, Describe(successor));
        }
        catch (DbUpdateException)
        {
            // Another administrator may have published a successor after our read.
            if (await db.ModerationPolicyVersions.AnyAsync(item => item.PreviousVersionId == currentId, ct)) return null;
            throw;
        }
        finally { db.Entry(successor).State = EntityState.Detached; }
    }

    private static ModerationPolicySnapshot Describe(ModerationPolicyVersion item) =>
        new(item.Id, item.PreviousVersionId, item.CreatedById, item.CreatedAt, item.AnalysisEnabled,
            item.FlaggedForReview, item.AutomaticHideEnabled, TextModerationPolicy.ReadRules(item.RulesJson)
                .OrderBy(rule => rule.Key, StringComparer.Ordinal)
                .Select(rule => new ModerationThreshold(rule.Key, rule.Value!.ReviewAt, rule.Value.HideAt)).ToArray());
}
