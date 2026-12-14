using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;

namespace Playtrough.Api.Catalog;

public sealed class GameMetadataCleanup(IServiceScopeFactory scopes, TimeProvider time, ILogger<GameMetadataCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var now = time.GetUtcNow().UtcDateTime;
                var expired = await db.Games.AsNoTracking().Where(game => game.MetadataExpiresAt <= now)
                    .Take(200).ToListAsync(stoppingToken);
                foreach (var game in expired)
                {
                    var expiry = game.MetadataExpiresAt;
                    if (!GameMetadata.Expire(game, now)) continue;
                    // A cover refresh may have finished since the cleanup read this row.
                    await db.Games.Where(row => row.Id == game.Id && row.MetadataExpiresAt == expiry)
                        .ExecuteUpdateAsync(update => update
                            .SetProperty(row => row.Name, game.Name)
                            .SetProperty(row => row.Slug, game.Slug)
                            .SetProperty(row => row.Summary, game.Summary)
                            .SetProperty(row => row.CoverImageUrl, game.CoverImageUrl)
                            .SetProperty(row => row.FirstReleaseDate, game.FirstReleaseDate)
                            .SetProperty(row => row.Platforms, game.Platforms)
                            .SetProperty(row => row.Genres, game.Genres)
                            .SetProperty(row => row.Developers, game.Developers)
                            .SetProperty(row => row.MetadataExpiresAt, game.MetadataExpiresAt)
                            .SetProperty(row => row.ProviderDetailsJson, game.ProviderDetailsJson), stoppingToken);
                }
                if (expired.Count == 200) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning("Metadata cleanup failed: {Type}.", error.GetType().Name); }
            await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken);
        }
    }
}
