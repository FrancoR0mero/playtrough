using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Authorization;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Events;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.Repositories.Interfaces;

namespace Playtrough.Api.Services.Implementations;

public sealed class UserSanctions(AppDbContext db, SanctionAccess access, ILookupNormalizer names,
    IRefreshTokenRepository refreshTokens, SanctionConnections connections, TimeProvider clock)
{
    internal async Task<AccountSanctions> MineAsync(int user, ModerationPageRequest request, CancellationToken ct)
    {
        var rows = await db.UserSanctions.AsNoTracking().Where(item => item.UserId == user)
            .OrderByDescending(item => item.StartsAt).ThenByDescending(item => item.Id)
            .Skip(request.Offset).Take(request.PageSize + 1).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        return new(await access.FindAsync(user, ct), Page(rows.Select(item => View(item, now)).ToArray(), request));
    }

    internal async Task<ModerationPage<ManagedSanction>> ListAsync(ManagedSanctionQuery request, CancellationToken ct)
    {
        var name = names.NormalizeName(request.Username?.Trim());
        var rows = await (from item in db.UserSanctions.AsNoTracking()
                          join user in db.Users.AsNoTracking() on item.UserId equals user.Id
                          where name == null || name == "" || user.NormalizedUserName == name
                          orderby item.StartsAt descending, item.Id descending
                          select new { Item = item, user.UserName })
            .Skip(request.Offset).Take(request.PageSize + 1).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        return Page(rows.Select(row => Managed(row.Item, row.UserName, now)).ToArray(), request);
    }

    internal async Task<(ManagedSanction? Value, string? Error)> IssueAsync(int actor, string username,
        UserSanctionKind kind, string reason, int? hours, CancellationToken ct)
    {
        var name = names.NormalizeName(username.Trim());
        var target = await db.Users.AsNoTracking().Where(user => user.NormalizedUserName == name)
            .Select(user => new { user.Id, user.UserName }).SingleOrDefaultAsync(ct);
        if (target is null) return (null, null);

        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync<(ManagedSanction? Value, string? Error)>(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await access.LockAsync(target.Id, token);
            var canManage = actor != target.Id && !await (from membership in db.UserRoles
                join role in db.Roles on membership.RoleId equals role.Id
                where membership.UserId == target.Id && role.Name == AppRoles.Admin
                select membership).AnyAsync(token);
            if (!canManage) return (null, "sanction_target_forbidden");
            if (!await db.Users.AnyAsync(user => user.Id == target.Id, token)) return (null, null);
            var now = clock.GetUtcNow().UtcDateTime;
            if (kind == UserSanctionKind.Suspension && await access.FindAsync(target.Id, token) is not null)
                return (null, "suspension_already_active");

            var item = new UserSanction
            {
                UserId = target.Id, ActorId = actor, Kind = kind, Reason = reason, StartsAt = now,
                EndsAt = hours is { } duration ? now.AddHours(duration) : null,
            };
            db.UserSanctions.Add(item);
            var notice = kind == UserSanctionKind.Warning
                ? OutboxEvents.Enqueue(db, target.Id, new ModerationWarningIssued(target.Id), now)
                : OutboxEvents.Enqueue(db, target.Id, new AccountSuspensionIssued(target.Id), now);
            try
            {
                if (kind == UserSanctionKind.Suspension)
                    await refreshTokens.RevokeAllActiveAsync(target.Id, now, token);
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return (Managed(item, target.UserName, now), null);
            }
            finally
            {
                db.Entry(item).State = EntityState.Detached;
                db.Entry(notice).State = EntityState.Detached;
            }
        }, ct);
        if (kind == UserSanctionKind.Suspension && result.Value is not null) connections.Abort(target.Id);
        return result;
    }

    internal async Task<(bool Found, bool Changed)> ReviewAsync(int actor, long id, string reason, CancellationToken ct)
    {
        var sanctions = db.UserSanctions.Where(item => item.Id == id);
        var user = await sanctions.Select(item => (int?)item.UserId).SingleOrDefaultAsync(ct);
        if (user is null || user == actor) return (false, false);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await access.LockAsync(user.Value, token);
            var now = clock.GetUtcNow().UtcDateTime;
            var changed = await sanctions.Where(item => item.ReviewedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ReviewedAt, now)
                    .SetProperty(item => item.ReviewedById, actor).SetProperty(item => item.ReviewReason, reason), token);
            await transaction.CommitAsync(token);
            return (true, changed == 1);
        }, ct);
    }

    private static ModerationPage<T> Page<T>(T[] rows, ModerationPageRequest request) =>
        new(rows.Take(request.PageSize).ToArray(), request.Page, request.PageSize, rows.Length > request.PageSize);

    private static ManagedSanction Managed(UserSanction item, string? name, DateTime now) =>
        new(View(item, now), item.UserId, name, item.ActorId, item.ReviewedById, item.ReviewReason);

    private static AccountSanction View(UserSanction item, DateTime now)
    {
        var warning = item.Kind == UserSanctionKind.Warning;
        var status = item.ReviewedAt is not null ? "reviewed" : warning ? "issued" : item.EndsAt > now ? "active" : "expired";
        return new(item.Id.ToString(CultureInfo.InvariantCulture), warning ? "warning" : "suspension",
            item.Reason, item.StartsAt, item.EndsAt, item.ReviewedAt, status);
    }
}
