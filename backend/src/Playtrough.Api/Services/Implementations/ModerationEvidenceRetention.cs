using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;

namespace Playtrough.Api.Services.Implementations;

internal sealed class ModerationEvidenceRetention(AppDbContext db, TimeProvider clock)
{
    internal const int Days = 90;

    public async Task ClearExpiredAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await ClearExpiredCaseEvidenceAsync(now, ct);
        var expired = db.ContentReports.Where(report => report.Evidence != null && db.ModerationCases.Any(item =>
            item.Id == report.CaseId && item.EvidenceExpiresAt <= now));
        while (!ct.IsCancellationRequested)
        {
            var ids = await expired.OrderBy(report => report.Id).Select(report => report.Id).Take(250).ToArrayAsync(ct);
            if (ids.Length == 0) return;
            await expired.Where(report => ids.Contains(report.Id)).ExecuteUpdateAsync(
                setters => setters.SetProperty(report => report.Evidence, (string?)null), ct);
        }
    }
    private async Task ClearExpiredCaseEvidenceAsync(DateTime now, CancellationToken ct)
    {
        var expired = db.ModerationCases.Where(item => item.AnalysisEvidence != null && item.EvidenceExpiresAt <= now);
        while (!ct.IsCancellationRequested)
        {
            var ids = await expired.Select(item => item.Id).Order().Take(250).ToArrayAsync(ct);
            if (ids.Length == 0) return;
            await expired.Where(item => ids.Contains(item.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.AnalysisEvidence, (string?)null), ct);
        }
    }
}

internal sealed class ModerationEvidenceWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ModerationEvidenceWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<ModerationEvidenceRetention>().ClearExpiredAsync(ct);
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Moderation evidence cleanup failed ({ExceptionType}).", error.GetType().Name);
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
