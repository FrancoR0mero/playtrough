using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Recommendations;
using Xunit;

namespace Playtrough.Tests;

public sealed class RecommendationApiTests
{
    private const string Route = "/api/recommendations/me";
    private const string Generate = Route + "/generations";
    internal const string MySqlTestConnection = "PLAYTROUGHT_RECOMMENDATION_API_TEST_MYSQL";

    [Fact]
    public async Task CacheIsPrivateAndFreeAndOnlyExplicitGenerationConsumesQuota()
    {
        var clock = Clock();
        var provider = new Provider();
        using var context = Context(clock, provider);
        using var guest = context.Factory.CreateClient();
        using var player = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (user, game) = await SeedAsync(db, clock);
        using var unauthorized = await guest.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Null((await Current(player)).Generation);
        Assert.Equal(3, (await Quota(player)).Remaining);
        Assert.Equal(0, provider.Calls);

        var operation = new GenerateRecommendationsRequest(Guid.NewGuid());
        var generated = await Post(player, operation);
        Assert.Equal("generated", generated.Source);
        Assert.Equal(game.Id, Assert.Single(generated.Generation.Items).GameId);
        Assert.Equal("cache", (await Post(player, operation with { Refresh = true })).Source);
        Assert.Equal("cache", (await Post(player, new(Guid.NewGuid()))).Source);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(1, (await Quota(player)).Used);
        var foreign = (await other.GetFromJsonAsync<RecommendationStateView>($"{Route}?userId={user}"))!;
        Assert.Null(foreign.Generation);
        Assert.Equal(0, (await Quota(other)).Used);

        db.LibraryEntries.Add(new LibraryEntry { UserId = user, GameId = game.Id, Status = LibraryStatus.Backlog,
            AddedAt = clock.UtcNow.UtcDateTime, StatusChangedOn = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime), ConcurrencyToken = Guid.NewGuid() });
        await db.SaveChangesAsync();
        Assert.True((await Current(player)).Generation!.IsStale);
        Assert.Equal(1, provider.Calls);
        Assert.Equal("generated", (await Post(player, new(Guid.NewGuid(), true))).Source);
        await db.LibraryEntries.ExecuteDeleteAsync();
        Assert.Equal(generated.Generation.Id, (await Current(player)).Generation!.Id);
        var previousMatch = await Post(player, new(Guid.NewGuid()));
        Assert.Equal("cache", previousMatch.Source);
        Assert.Equal(generated.Generation.Id, previousMatch.Generation.Id);
        Assert.Equal(2, provider.Calls);
        await Post(player, new(Guid.NewGuid(), true));
        using var exhausted = await player.PostAsJsonAsync(Generate, new GenerateRecommendationsRequest(Guid.NewGuid(), true));
        Assert.Equal(HttpStatusCode.TooManyRequests, exhausted.StatusCode);
        Assert.Equal("quota_exhausted", (await exhausted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal("cache", (await Post(player, new(Guid.NewGuid()))).Source);
        Assert.Equal(3, provider.Calls);
        Assert.Equal(0, (await Quota(player)).Remaining);
    }

    [Fact]
    public async Task FailedAndExpiredReservationsReleaseQuotaAndUtcRolloverResetsTheWindow()
    {
        var clock = Clock();
        var provider = new Provider { Generate = (_, _) => throw new RecommendationProviderException(RecommendationFailure.Timeout) };
        using var context = Context(clock, provider, fails: 2);
        using var player = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (user, _) = await SeedAsync(db, clock);
        using var timeout = await player.PostAsJsonAsync(Generate, new GenerateRecommendationsRequest(Guid.NewGuid(), true));
        Assert.Equal(HttpStatusCode.GatewayTimeout, timeout.StatusCode);
        Assert.Equal(3, (await Quota(player)).Remaining);

        // Simulate a process terminating before its failed reservation can be released.
        await db.RecommendationUsage.ExecuteUpdateAsync(set => set.SetProperty(row => row.LeaseId, Guid.NewGuid())
            .SetProperty(row => row.LeaseExpiresAt, clock.UtcNow.UtcDateTime.AddSeconds(1)));
        Assert.True((await Quota(player)).InProgress);
        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        Assert.False((await Quota(player)).InProgress);
        using var exhausted = await player.PostAsJsonAsync(Generate, new GenerateRecommendationsRequest(Guid.NewGuid(), true));
        Assert.Equal("attempts_exhausted", (await exhausted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(1, provider.Calls);
        var reset = (await Quota(player)).ResetsAt;
        clock.UtcNow = new DateTimeOffset(reset, TimeSpan.Zero);
        Assert.Equal(3, (await Quota(player)).Remaining);
        Assert.True((await Quota(player)).CanGenerate);
        provider.Generate = null;
        await Post(player, new(Guid.NewGuid(), true));
        Assert.Equal(1, (await Quota(player)).Used);
        Assert.Equal(user, await db.RecommendationUsage.Select(row => row.UserId).SingleAsync());
    }

    [Fact]
    public async Task AnInFlightDowngradeRevalidatesQuotaAndRollsBackPublication()
    {
        var clock = Clock();
        var provider = new Provider();
        using var context = Context(clock, provider);
        using var player = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (user, _) = await SeedAsync(db, clock);
        var premium = await db.SubscriptionPlans.SingleAsync(plan => plan.Code == SubscriptionPlanCode.Premium);
        db.UserSubscriptions.Add(new UserSubscription { UserId = user, PlanId = premium.Id,
            Status = UserSubscriptionStatus.Active, PaidThrough = clock.UtcNow.UtcDateTime.AddDays(1) });
        db.RecommendationUsage.Add(new RecommendationUsage { UserId = user, WindowStart = clock.UtcNow.UtcDateTime.Date, Used = 3 });
        await db.SaveChangesAsync();
        Assert.Equal(15, (await Quota(player)).Limit);
        provider.Generate = async (payload, ct) =>
        {
            await db.UserSubscriptions.ExecuteUpdateAsync(set => set.SetProperty(row => row.PaidThrough, clock.UtcNow.UtcDateTime), ct);
            return Provider.Answer(payload);
        };

        using var response = await player.PostAsJsonAsync(Generate, new GenerateRecommendationsRequest(Guid.NewGuid(), true));
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Empty(await db.RecommendationGenerations.ToArrayAsync());
        var quota = await Quota(player);
        Assert.Equal("free", quota.Plan);
        Assert.Equal(3, quota.Used);
        Assert.False(quota.InProgress);
    }

    [Fact]
    public async Task AChangedContextRollsBackConsumptionAndAnUnexpiredRetryCanRecoverAnAbandonedLease()
    {
        var clock = Clock();
        var provider = new Provider();
        using var context = Context(clock, provider);
        using var player = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (user, game) = await SeedAsync(db, clock);
        var abandoned = Guid.NewGuid();
        db.RecommendationUsage.Add(new RecommendationUsage { UserId = user, WindowStart = clock.UtcNow.UtcDateTime.Date,
            LeaseId = abandoned, LeaseExpiresAt = clock.UtcNow.UtcDateTime });
        await db.SaveChangesAsync();
        provider.Generate = async (payload, ct) =>
        {
            db.LibraryEntries.Add(new LibraryEntry { UserId = user, GameId = game.Id, Status = LibraryStatus.Backlog,
                AddedAt = clock.UtcNow.UtcDateTime, StatusChangedOn = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime),
                ConcurrencyToken = Guid.NewGuid() });
            await db.SaveChangesAsync(ct);
            return Provider.Answer(payload);
        };
        using var changed = await player.PostAsJsonAsync(Generate, new GenerateRecommendationsRequest(Guid.NewGuid(), true));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("context_changed", (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, (await Quota(player)).Used);
        Assert.Empty(await db.RecommendationGenerations.ToArrayAsync());
        Assert.Equal(2, await db.RecommendationUsage.Select(row => row.FailedAttempts).SingleAsync());
        Assert.Null(await db.RecommendationUsage.Select(row => row.LeaseId).SingleAsync());

        provider.Generate = null;
        await Post(player, new(Guid.NewGuid(), true));
        Assert.Equal(1, (await Quota(player)).Used);
    }

    [RecommendationApiMySqlFact]
    public async Task ConcurrentSessionsShareOneMysqlLeaseAndOneGeneration()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_recommendation_api_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local recommendation API MySQL schema.");
        await using var schema = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options);
        await schema.Database.EnsureCreatedAsync();
        var clock = Clock();
        var provider = new Provider();
        using var context = Context(clock, provider, configure: services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection.ConnectionString));
        });
        using var player = await context.AuthenticatedClientAsync();
        using var second = await context.LoginClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SeedAsync(db, clock);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Generate = async (payload, ct) =>
        {
            started.TrySetResult();
            await finish.Task.WaitAsync(ct);
            return Provider.Answer(payload);
        };
        var operation = new GenerateRecommendationsRequest(Guid.NewGuid(), true);
        var pending = Post(player, operation);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True((await Quota(second)).InProgress);
            using var conflict = await second.PostAsJsonAsync(Generate, new GenerateRecommendationsRequest(Guid.NewGuid(), true));
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal("generation_in_progress", (await conflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        finally { finish.TrySetResult(); }
        var accepted = await pending;
        var duplicate = await Post(second, operation);
        Assert.Equal("cache", duplicate.Source);
        Assert.Equal(accepted.Generation.Id, duplicate.Generation.Id);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(1, await db.RecommendationGenerations.CountAsync());
        Assert.Equal(1, (await Quota(second)).Used);
    }

    private static GamesApiTestContext Context(CatalogPersistenceClock clock, Provider provider, int fails = 5,
        Action<IServiceCollection>? configure = null)
        => new(concurrent: true, clock: clock, configure: services =>
        {
            services.PostConfigure<RecommendationOptions>(options =>
            {
                options.Enabled = true;
                options.ApiKey = "fixture-not-a-real-gemini-key";
                options.MaxFailedAttemptsPerDay = fails;
            });
            services.RemoveAll<IRecommendationProvider>();
            services.AddSingleton<IRecommendationProvider>(provider);
            configure?.Invoke(services);
        });

    private static CatalogPersistenceClock Clock()
        // The quota clock starts ten seconds before its UTC reset.
        => new() { UtcNow = new(DateTime.UtcNow.Date.AddDays(1).AddSeconds(-10), TimeSpan.Zero) };

    private static async Task<(int User, Game Game)> SeedAsync(AppDbContext db, CatalogPersistenceClock clock)
    {
        var user = await db.Users.Where(row => row.UserName == "games_user_1").Select(row => row.Id).SingleAsync();
        var game = new Game { ExternalId = 1, Provider = "fake", Name = "Aventura", Genres = ["Aventura"],
            CreatedAt = clock.UtcNow.UtcDateTime, UpdatedAt = clock.UtcNow.UtcDateTime };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        return (user, game);
    }

    private static async Task<RecommendationRequestView> Post(HttpClient client, GenerateRecommendationsRequest request)
    {
        using var response = await client.PostAsJsonAsync(Generate, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RecommendationRequestView>())!;
    }

    private static async Task<RecommendationQuotaView> Quota(HttpClient client)
        => (await client.GetFromJsonAsync<RecommendationQuotaView>(Route + "/quota"))!;

    private static async Task<RecommendationStateView> Current(HttpClient client)
        => (await client.GetFromJsonAsync<RecommendationStateView>(Route))!;

    private sealed class Provider : IRecommendationProvider
    {
        private int calls;
        internal int Calls => Volatile.Read(ref calls);
        internal Func<JsonElement, CancellationToken, Task<RecommendationResult>>? Generate { get; set; }

        public Task<RecommendationResult> GenerateAsync(JsonElement context, CancellationToken ct = default)
        {
            Interlocked.Increment(ref calls);
            return Generate?.Invoke(context, ct) ?? Task.FromResult(Answer(context));
        }

        internal static RecommendationResult Answer(JsonElement context)
            => new(new RecommendationOptions().Model, [new(context.GetProperty("candidates")[0].GetProperty("gameId").GetInt32(), "Aventura afín.")]);
    }
}

public sealed class RecommendationApiMySqlFactAttribute : FactAttribute
{
    public RecommendationApiMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecommendationApiTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local recommendation API MySQL schema.";
    }
}
