using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;

namespace Playtrough.Api.Services.Implementations;

public sealed class SanctionAccess(AppDbContext db, TimeProvider clock)
{
    internal static IQueryable<UserSanction> Active(AppDbContext db, DateTime now) =>
        db.UserSanctions.AsNoTracking().Where(item => item.Kind == UserSanctionKind.Suspension
            && item.ReviewedAt == null && item.StartsAt <= now && item.EndsAt > now);

    internal Task<AccountSuspension?> FindAsync(int id, CancellationToken ct) =>
        Active(db, clock.GetUtcNow().UtcDateTime).Where(item => item.UserId == id)
            .OrderByDescending(item => item.EndsAt).Select(item => new AccountSuspension(item.Reason, item.EndsAt!.Value))
            .FirstOrDefaultAsync(ct);

    // Acquired before reading sanctions or writing refresh tokens/chat messages, using the same transaction as the caller.
    internal Task LockAsync(int id, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A user sanction lock requires a transaction.");
        return db.Users.Where(user => user.Id == id).ExecuteUpdateAsync(
            setters => setters.SetProperty(user => user.ConcurrencyStamp, user => user.ConcurrencyStamp), ct);
    }

    internal async Task<AccountSuspension?> LockAndFindAsync(int id, CancellationToken ct)
    {
        await LockAsync(id, ct);
        return await FindAsync(id, ct);
    }

    internal Task<int[]> SuspendedUsersAsync(int[] users, CancellationToken ct) =>
        Active(db, clock.GetUtcNow().UtcDateTime).Where(item => users.Contains(item.UserId)).Select(item => item.UserId)
            .Union(db.Users.Where(user => users.Contains(user.Id) && user.ClosedAt != null).Select(user => user.Id))
            .ToArrayAsync(ct);

    internal Task<bool> IsClosedAsync(int id, CancellationToken ct) =>
        db.Users.AnyAsync(user => user.Id == id && user.ClosedAt != null, ct);
}
