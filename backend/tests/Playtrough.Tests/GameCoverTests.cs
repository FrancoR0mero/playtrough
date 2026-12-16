using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Games;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Interfaces;
using Xunit;

namespace Playtrough.Tests;

public sealed class GameCoverTests
{
    [Fact]
    public async Task MissingExpiredAndBrokenCoversRecoverThroughTheBatchEndpoint()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Mock<IGameDataProvider>();
        provider.Setup(value => value.GetByExternalIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (int id, CancellationToken ct) =>
            {
                await release.Task.WaitAsync(ct);
                return GamePersistenceTestContext.Details(id) with
                {
                    CoverUrlLarge = $"https://images.example.test/{id}-fresh.webp",
                };
            });
        using var context = new GamesApiTestContext(concurrent: true, configure: services =>
        {
            services.RemoveAll<IGameDataProvider>();
            services.AddSingleton(provider.Object);
            services.PostConfigure<GameBrainOptions>(options =>
            {
                options.Enabled = true;
                options.ApiKey = "test-key";
            });
        });
        using var client = await context.AuthenticatedClientAsync();
        var now = DateTime.UtcNow;
        int[] ids;
        using (var scope = context.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var games = new[]
            {
                new Game { Provider = "gamebrain", ExternalId = 41, GameBrainId = 41, Name = "Missing",
                    MetadataExpiresAt = now.AddHours(2), CreatedAt = now, UpdatedAt = now },
                new Game { Provider = "gamebrain", ExternalId = 42, GameBrainId = 42, Name = "Expired",
                    CoverImageUrl = "https://images.example.test/stale.webp",
                    MetadataExpiresAt = now.AddHours(-2), CreatedAt = now, UpdatedAt = now },
                new Game { Provider = "gamebrain", ExternalId = 43, GameBrainId = 43, Name = "Broken",
                    CoverImageUrl = "https://images.example.test/broken.webp",
                    MetadataExpiresAt = now.AddHours(2), CreatedAt = now, UpdatedAt = now },
            };
            db.Games.AddRange(games);
            await db.SaveChangesAsync();
            ids = games.Select(game => game.Id).ToArray();
        }

        var request = new GameCoverRequest([.. ids, ids[0]], [ids[2]]);
        async Task<Dictionary<int, GameCoverDto>> ReadAsync()
        {
            using var response = await client.PostAsJsonAsync("/api/games/covers", request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<GameCoverDto[]>())!.ToDictionary(row => row.GameId);
        }

        try
        {
            var initial = await ReadAsync();
            Assert.Equal(3, initial.Count);
            Assert.Null(initial[ids[0]].CoverUrl);
            Assert.Null(initial[ids[1]].CoverUrl);
            Assert.Equal("https://images.example.test/broken.webp", initial[ids[2]].CoverUrl);
            Assert.All(initial.Values, row => Assert.Equal(10, row.CheckAfterSeconds));
            await ReadAsync();
        }
        finally
        {
            release.TrySetResult();
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var rows = await ReadAsync();
            if (ids.Select((id, index) => rows[id].CoverUrl ==
                $"https://images.example.test/{41 + index}-fresh.webp").All(updated => updated)) break;
            await Task.Delay(50, deadline.Token);
        }
        provider.Verify(value => value.GetByExternalIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [Fact]
    public async Task RejectsMissingOversizedAndInvalidBatches()
    {
        using var context = new GamesApiTestContext();
        using var client = await context.AuthenticatedClientAsync();
        foreach (var request in new object[]
        {
            new { },
            new GameCoverRequest([], null),
            new GameCoverRequest(Enumerable.Range(1, 41).ToArray(), null),
            new GameCoverRequest([0], null),
        })
        {
            using var response = await client.PostAsJsonAsync("/api/games/covers", request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }
}
