using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Catalog;

public sealed class GameCoverRefresh(IServiceScopeFactory scopes, IOptions<GameBrainOptions> options,
    IMemoryCache cache, TimeProvider time, ILogger<GameCoverRefresh> logger) : BackgroundService
{
    private readonly Channel<int> queue = Channel.CreateBounded<int>(128);
    private readonly ConcurrentDictionary<int, byte> pending = new();
    private static readonly TimeSpan DefaultRetry = TimeSpan.FromMinutes(1);

    public int? Request(int gameId)
    {
        if (!options.Value.Enabled) return null;
        if (cache.TryGetValue(("game-cover-retry", gameId), out DateTimeOffset retryAt))
            return (int)Math.Ceiling(Math.Max(1, (retryAt - time.GetUtcNow()).TotalSeconds));

        if (pending.TryAdd(gameId, 0) && !queue.Writer.TryWrite(gameId))
            pending.TryRemove(gameId, out _);
        return 10;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => options.Value.Enabled
            ? Task.WhenAll(RefreshQueuedAsync(stoppingToken), ScheduleDueAsync(stoppingToken))
            : Task.CompletedTask;

    private async Task RefreshQueuedAsync(CancellationToken ct)
    {
        await foreach (var gameId in queue.Reader.ReadAllAsync(ct))
        {
            var retry = DefaultRetry;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var externalId = await db.Games.Where(game => game.Id == gameId)
                    .Select(game => game.GameBrainId).SingleOrDefaultAsync(ct);
                if (externalId is { } id)
                {
                    var game = await scope.ServiceProvider.GetRequiredService<GameService>().RefreshMetadataAsync(id, ct);
                    if (game.CoverImageUrl is null && game.MetadataExpiresAt > time.GetUtcNow().UtcDateTime)
                        retry = TimeSpan.FromMinutes(30);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Could not refresh cover for game {GameId}: {FailureType}.", gameId, ex.GetType().Name);
            }
            finally
            {
                cache.Set(("game-cover-retry", gameId), time.GetUtcNow().Add(retry), retry);
                pending.TryRemove(gameId, out _);
            }
        }
    }

    private async Task ScheduleDueAsync(CancellationToken ct)
    {
        var after = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var soon = time.GetUtcNow().UtcDateTime.AddHours(1);
                var games = await db.Games.AsNoTracking()
                    .Where(game => game.Id > after && game.GameBrainId != null &&
                        (game.MetadataExpiresAt == null || game.MetadataExpiresAt <= soon || game.CoverImageUrl == null) &&
                        (db.LibraryEntries.Any(entry => entry.GameId == game.Id) ||
                            db.TimelineEntries.Any(entry => entry.GameId == game.Id && entry.FeedEligible && !entry.IsHidden)))
                    .OrderBy(game => game.Id).Select(game => game.Id).Take(20).ToListAsync(ct);
                foreach (var gameId in games) Request(gameId);
                after = games.Count == 20 ? games[^1] : 0;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Could not schedule game covers: {FailureType}.", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromMinutes(1), time, ct);
        }
    }
}
