using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Events;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class ModerationResolution(AppDbContext db, ContentModerationVisibility visibility, TimeProvider clock)
{
    internal async Task<(ModerationResolutionDto? Resolution, string? Conflict)> ResolveAsync(
        long caseId, int actor, Guid expectedToken, ModerationAction action, string reason, CancellationToken ct,
        bool reviewingAppeal = false)
    {
        return await db.Database.CreateExecutionStrategy().ExecuteAsync<(ModerationResolutionDto? Resolution, string? Conflict)>(async token =>
        {
            // MySQL repeatable read would reuse the snapshot taken before we lock the content.
            await using var transaction = db.Database.ProviderName == "MySql.EntityFrameworkCore"
                ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token)
                : await db.Database.BeginTransactionAsync(token);
            var cases = db.ModerationCases.AsNoTracking().Where(item => item.Id == caseId && item.ContentOwnerId != actor);
            var restore = action == ModerationAction.Restore;
            var before = ModerationCaseStatus.InReview;
            var eligible = cases.Where(item => item.AssignedModeratorId == actor);
            if (reviewingAppeal)
            {
                var current = await cases.SingleOrDefaultAsync(token);
                if (current is null) return (null, null);
                before = current.Status;
                eligible = cases.Where(item => item.Status == ModerationCaseStatus.Open || item.Status == ModerationCaseStatus.Resolved
                    || item.Status == ModerationCaseStatus.InReview && item.AssignedModeratorId == actor);
            }
            else if (restore && !await cases.AnyAsync(item => item.Status == ModerationCaseStatus.InReview, token))
                before = ModerationCaseStatus.Resolved;
            var after = action == ModerationAction.Dismiss ? ModerationCaseStatus.Dismissed : ModerationCaseStatus.Resolved;
            var nextToken = Guid.NewGuid();
            var now = clock.GetUtcNow().UtcDateTime;
            var expiry = now.AddDays(ModerationEvidenceRetention.Days);

            // Reserve the decision before reading the case or touching the target.
            var updated = await eligible.Where(item => item.Status == before
                    && item.ConcurrencyToken == expectedToken)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, after)
                    .SetProperty(item => item.AssignedModeratorId, actor)
                    .SetProperty(item => item.ConcurrencyToken, nextToken)
                    .SetProperty(item => item.EvidenceExpiresAt, item => item.EvidenceExpiresAt ?? expiry), token);
            if (updated != 1)
                return (null, await cases.AnyAsync(token) ? "moderation_case_conflict" : null);

            var item = await cases.SingleAsync(token);
            var appeal = reviewingAppeal || restore
                ? await ModerationAppeals.PendingFor(db, caseId).SingleOrDefaultAsync(token) : null;
            if (reviewingAppeal && appeal is null) return (null, "moderation_case_conflict");
            if (reviewingAppeal && !restore)
            {
                var appealNotice = await ModerationAppeals.CloseAsync(db, appeal!, actor, false, reason, now, token);
                try
                {
                    await db.SaveChangesAsync(token);
                    await transaction.CommitAsync(token);
                    return (new ModerationResolutionDto(TextId(caseId), TextId(appeal!.DecisionId), Label(action),
                        Label(after), Label(ModerationContentState.HiddenByModeration), nextToken, now), null);
                }
                finally { db.Entry(appealNotice).State = EntityState.Detached; }
            }

            var automaticHide = await HasAutomaticHideAsync(db, caseId, token);
            if (restore && (before == ModerationCaseStatus.InReview && !automaticHide || !await CanRestoreAsync(db, caseId, token)))
                return (null, "moderation_case_conflict");
            if (automaticHide && action is ModerationAction.Warn or ModerationAction.Dismiss)
                return (null, "moderation_case_conflict");
            var recorded = automaticHide && action == ModerationAction.Hide ? ModerationAction.ConfirmHide : action;

            bool? hidden = action switch { ModerationAction.Hide => true, ModerationAction.Restore => false, _ => null };
            var change = await visibility.ApplyAsync(item.ContentType, item.ContentId, hidden,
                hidden.HasValue ? item.ContentVersion : null, token);
            if (hidden.HasValue && change.Result == ModerationVisibilityResult.Missing)
                return (null, "moderation_content_unavailable");
            if (change.Result == ModerationVisibilityResult.VersionChanged)
                return (null, "moderation_content_changed");
            if (restore && change.Result != ModerationVisibilityResult.Changed)
                return (null, "moderation_case_conflict");

            var decision = new ModerationDecision
            {
                CaseId = caseId, ActorId = actor, Action = recorded, Reason = reason, ContentVersion = item.ContentVersion,
                PreviousStatus = before, ResultingStatus = after, PreviousVisibility = change.Before,
                ResultingVisibility = change.After, Source = ModerationCaseSource.Human, CreatedAt = now,
            };
            var notice = appeal is not null
                ? await ModerationAppeals.CloseAsync(db, appeal, actor, true, reason, now, token)
                : recorded == ModerationAction.ConfirmHide ? null : await EnqueueNoticeAsync(item, action, now, token);
            db.ModerationDecisions.Add(decision);
            var warning = action == ModerationAction.Warn && await db.Users.AnyAsync(user => user.Id == item.ContentOwnerId, token)
                ? new UserSanction { UserId = item.ContentOwnerId, ActorId = actor, Kind = UserSanctionKind.Warning,
                    Reason = UserSanction.CaseWarningReason, StartsAt = now, Decision = decision }
                : null;
            if (warning is not null) db.UserSanctions.Add(warning);
            try
            {
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return (new ModerationResolutionDto(TextId(caseId), TextId(decision.Id), Label(recorded), Label(after),
                    Label(change.After), nextToken, now), null);
            }
            finally
            {
                if (warning is not null) db.Entry(warning).State = EntityState.Detached;
                db.Entry(decision).State = EntityState.Detached;
                if (notice is not null) db.Entry(notice).State = EntityState.Detached;
            }
        }, ct);
    }

    internal static async Task<bool> HasAutomaticHideAsync(AppDbContext db, long id, CancellationToken ct)
        => await db.ModerationDecisions.AnyAsync(item => item.CaseId == id &&
            item.Action == ModerationAction.Hide && item.Source == ModerationCaseSource.Ai, ct)
            && !await db.ModerationDecisions.AnyAsync(item => item.CaseId == id && item.Action == ModerationAction.Restore, ct);

    internal static async Task<bool> CanRestoreAsync(AppDbContext db, long id, CancellationToken ct)
    {
        var decisions = db.ModerationDecisions.Where(item => item.CaseId == id);
        return await decisions.AnyAsync(item => item.Action == ModerationAction.Hide &&
                item.ResultingVisibility == ModerationContentState.HiddenByModeration, ct)
            && !await decisions.AnyAsync(item => item.Action == ModerationAction.Restore, ct);
    }

    private async Task<OutboxMessage> EnqueueNoticeAsync(ModerationCase item, ModerationAction action, DateTime now, CancellationToken ct)
    {
        if (action == ModerationAction.Dismiss)
        {
            // Report inserts lock the case before allocating an ID, so later reports fall outside this cutoff.
            var lastReport = await db.ContentReports.Where(report => report.CaseId == item.Id).MaxAsync(report => (long?)report.Id, ct);
            return OutboxEvents.Enqueue(db, item.Id, new ModerationCaseDismissed(item.Id, lastReport ?? 0), now);
        }

        return action switch
        {
            ModerationAction.Hide => OutboxEvents.Enqueue(db, item.Id, new ModerationDecisionApplied(item.ContentOwnerId), now),
            ModerationAction.Warn => OutboxEvents.Enqueue(db, item.Id, new ModerationWarningIssued(item.ContentOwnerId), now),
            ModerationAction.Restore => OutboxEvents.Enqueue(db, item.Id, new ModerationContentRestored(item.ContentOwnerId), now),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    private static string TextId(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static string Label<T>(T value) where T : struct, Enum
        => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
