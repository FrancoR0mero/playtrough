using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Recommendations;

public sealed record RecommendationQuotaView(string Plan, int? Limit, int Used, int? Remaining, DateTime ResetsAt,
    bool Available, bool InProgress, bool CanGenerate);

internal enum RecommendationQuotaFailure { Disabled, AlreadyRunning, LimitReached, AttemptsReached, ReservationExpired }

internal sealed class RecommendationQuotaException(RecommendationQuotaFailure failure)
    : Exception($"Recommendation quota failure: {failure}.")
{
    internal RecommendationQuotaFailure Failure { get; } = failure;
}

internal sealed class RecommendationQuota(AppDbContext db, EntitlementService entitlements,
    IOptions<RecommendationOptions> options, TimeProvider clock)
{
    private static readonly TimeZoneInfo QuotaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");

    internal async Task<RecommendationQuotaView> ReadAsync(int userId, CancellationToken ct)
    {
        var access = await entitlements.ResolveAsync(userId, ct);
        var row = await Owned(userId).AsNoTracking().SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var window = WindowDate(now);
        var limit = Limit(access);
        var (used, failed, running) = Usage(row, now, window);
        var reservedToday = running && IsCurrentWindow(row!, now, window);
        int? remaining = limit is int capped ? Math.Max(0, capped - used - (reservedToday ? 1 : 0)) : null;
        var resetsAt = TimeZoneInfo.ConvertTimeToUtc(window.AddDays(1), QuotaTimeZone);
        return new(access.PlanCode, limit, used, remaining, resetsAt, limit != 0, running,
            (remaining is null or > 0) && !running && failed < options.Value.MaxFailedAttemptsPerDay);
    }

    internal async Task<Guid> ReserveAsync(int userId, CancellationToken ct)
    {
        await EnsureRowAsync(userId, ct);
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted;
        await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);
        var owned = Owned(userId);
        await LockAsync(owned, ct);
        var row = await owned.AsNoTracking().SingleAsync(ct);
        var access = await entitlements.ResolveAsync(userId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var window = WindowDate(now);
        var limit = Limit(access);
        var (used, failed, running) = Usage(row, now, window);
        if (limit == 0) throw new RecommendationQuotaException(RecommendationQuotaFailure.Disabled);
        if (running) throw new RecommendationQuotaException(RecommendationQuotaFailure.AlreadyRunning);
        if (limit is int capped && used >= capped) throw new RecommendationQuotaException(RecommendationQuotaFailure.LimitReached);
        if (failed >= options.Value.MaxFailedAttemptsPerDay)
            throw new RecommendationQuotaException(RecommendationQuotaFailure.AttemptsReached);

        var lease = Guid.NewGuid();
        var expiry = now.AddSeconds(options.Value.TimeoutSeconds + 90);
        await owned.ExecuteUpdateAsync(set => set.SetProperty(row => row.WindowStart, window)
            .SetProperty(row => row.Used, used).SetProperty(row => row.FailedAttempts, failed)
            .SetProperty(row => row.LeaseId, lease).SetProperty(row => row.LeaseExpiresAt, expiry), ct);
        await transaction.CommitAsync(ct);
        return lease;
    }

    internal async Task ConsumeAsync(int userId, Guid lease, CancellationToken ct)
    {
        // The generation service calls this within the transaction that persists the validated result.
        var owned = Owned(userId);
        await LockAsync(owned, ct);
        var row = await owned.AsNoTracking().SingleAsync(ct);
        var access = await entitlements.ResolveAsync(userId, ct);
        if (row.LeaseId != lease || row.LeaseExpiresAt <= clock.GetUtcNow().UtcDateTime)
            throw new RecommendationQuotaException(RecommendationQuotaFailure.ReservationExpired);
        var limit = Limit(access);
        if (limit == 0) throw new RecommendationQuotaException(RecommendationQuotaFailure.Disabled);
        if (limit is int capped && row.Used >= capped) throw new RecommendationQuotaException(RecommendationQuotaFailure.LimitReached);
        await owned.ExecuteUpdateAsync(set => set.SetProperty(row => row.Used, row => row.Used + 1)
            .SetProperty(row => row.LeaseId, (Guid?)null).SetProperty(row => row.LeaseExpiresAt, (DateTime?)null), ct);
    }

    internal Task ReleaseAsync(int userId, Guid lease, bool failed, CancellationToken ct)
        => Owned(userId).Where(row => row.LeaseId == lease).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.FailedAttempts, row => row.FailedAttempts + (failed ? 1 : 0))
            .SetProperty(row => row.LeaseId, (Guid?)null).SetProperty(row => row.LeaseExpiresAt, (DateTime?)null), ct);

    private async Task EnsureRowAsync(int userId, CancellationToken ct)
    {
        var owned = Owned(userId);
        if (await owned.AnyAsync(ct)) return;
        var row = new RecommendationUsage { UserId = userId, WindowStart = WindowDate(clock.GetUtcNow().UtcDateTime) };
        db.RecommendationUsage.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (!ct.IsCancellationRequested)
        {
            if (!await owned.AnyAsync(ct)) throw;
        }
        finally { db.Entry(row).State = EntityState.Detached; }
    }

    private IQueryable<RecommendationUsage> Owned(int userId) => db.RecommendationUsage.Where(row => row.UserId == userId);

    private static Task LockAsync(IQueryable<RecommendationUsage> owned, CancellationToken ct)
        => owned.ExecuteUpdateAsync(set => set.SetProperty(row => row.Used, row => row.Used), ct);

    private static int? Limit(EntitlementService.Access access)
        => access.Benefits.Any(benefit => benefit.IsAvailable && benefit.Key == PlanBenefit.RecommendationsUnlimited)
            ? null
            : access.Benefits.SingleOrDefault(benefit => benefit.IsAvailable && benefit.Key == PlanBenefit.RecommendationsPerDay)?.Value ?? 0;

    private static DateTime WindowDate(DateTime now)
        => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(now, QuotaTimeZone).Date, DateTimeKind.Unspecified);

    // A row from an older deployment may already have rolled over at midnight UTC.
    private static bool IsCurrentWindow(RecommendationUsage row, DateTime now, DateTime window)
        => row.WindowStart == window || row.WindowStart == now.Date;

    private static (int Used, int Failed, bool Running) Usage(RecommendationUsage? row, DateTime now, DateTime window)
    {
        var running = row?.LeaseId is not null && row.LeaseExpiresAt > now;
        return row is not null && IsCurrentWindow(row, now, window)
            ? (row.Used, row.FailedAttempts + (!running && row.LeaseId is not null ? 1 : 0), running)
            : (0, 0, running);
    }
}
