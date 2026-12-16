using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Recommendations;
using Xunit;

namespace Playtrough.Tests;

public sealed class RecommendationGenerationTests
{
    internal const string MySqlTestConnection = "PLAYTROUGHT_RECOMMENDATION_GENERATION_TEST_MYSQL";
    private static readonly DateTimeOffset Now = new(2026, 9, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SavesOnlyTheValidatedResultAndReturnsLocalMetadataForTheOwner()
    {
        await using var fixture = await Fixture.CreateAsync();
        var other = new ApplicationUser { UserName = "other" };
        fixture.Db.Users.Add(other);
        await fixture.Db.SaveChangesAsync();
        var operation = Guid.NewGuid();
        var calls = 0;
        var service = Service(fixture.Db, new Provider((context, _) =>
        {
            calls++;
            Assert.Null(fixture.Db.Database.CurrentTransaction);
            var candidates = context.GetProperty("candidates").EnumerateArray().Select(x => x.GetProperty("gameId").GetInt32());
            Assert.Contains(fixture.Backlog.Id, candidates);
            Assert.Contains(fixture.Outside.Id, candidates);
            return Task.FromResult(Output(new(fixture.Outside.Id, "  Exploración afín.  "), new(fixture.Backlog.Id, "Aventura cooperativa 🎮.")));
        }), fixture.Clock);

        var first = await service.GenerateAsync(fixture.User.Id, operation);
        Assert.Equal(new[] { fixture.Outside.Id, fixture.Backlog.Id }, first.Items.Select(item => item.GameId));
        Assert.Equal(new RecommendedGame(fixture.Outside.Id, fixture.Outside.Name, fixture.Outside.CoverImageUrl,
            $"/api/games/local/{fixture.Outside.Id}", "Exploración afín."), first.Items[0]);
        Assert.Null(first.Items[1].CoverUrl);
        Assert.False(first.IsStale);
        Assert.Equal(Now.AddHours(24).UtcDateTime, first.ExpiresAt);
        var retry = await service.GenerateAsync(fixture.User.Id, operation);
        Assert.Equal(first.Id, retry.Id);
        Assert.Equal(1, calls);
        Assert.NotNull(await service.LatestAsync(fixture.User.Id));
        Assert.Null(await service.LatestAsync(other.Id));
        var row = await fixture.Db.RecommendationGenerations.AsNoTracking().Include(item => item.Items).SingleAsync();
        Assert.Equal(fixture.User.Id, row.UserId);
        Assert.Equal(operation, row.OperationId);
        Assert.Equal("gemini", row.Provider);
        Assert.Equal(64, row.ContextHash.Length);
        Assert.Equal(64, row.PromptVersion.Length);
        Assert.Equal(2, row.Items.Count);
    }

    [Theory]
    [InlineData("unknown_id")]
    [InlineData("duplicate")]
    [InlineData("html")]
    [InlineData("link")]
    [InlineData("markdown_link")]
    [InlineData("oversize")]
    [InlineData("wrong_model")]
    public async Task InvalidSuggestionsDoNotLeaveAStoredGeneration(string scenario)
    {
        await using var fixture = await Fixture.CreateAsync();
        var id = fixture.Backlog.Id;
        var response = scenario switch
        {
            "unknown_id" => Output(new RecommendationSuggestion(int.MaxValue, "Inventado")),
            "duplicate" => Output(new(id, "Primero"), new(id, "Repetido")),
            "html" => Output(new RecommendationSuggestion(id, "<img src=x>")),
            "link" => Output(new RecommendationSuggestion(id, "Tomá este enlace https://example.test")),
            "markdown_link" => Output(new RecommendationSuggestion(id, "[Abrir](otro)")),
            "oversize" => Output(new RecommendationSuggestion(id, new string('a', 241))),
            _ => new RecommendationResult("wrong-model", [new(id, "Juego válido")]),
        };
        var service = Service(fixture.Db, new Provider((_, _) => Task.FromResult(response)), fixture.Clock);
        var error = await Assert.ThrowsAsync<RecommendationProviderException>(() => service.GenerateAsync(fixture.User.Id, Guid.NewGuid()));
        Assert.Equal(RecommendationFailure.InvalidResponse, error.Failure);
        Assert.Empty(await fixture.Db.RecommendationGenerations.ToArrayAsync());
    }

    [Fact]
    public async Task RejectsAChangedContextDuringGenerationAndHidesPreviouslyEligibleItems()
    {
        await using var fixture = await Fixture.CreateAsync();
        var op = Guid.NewGuid();
        var service = Service(fixture.Db, new Provider(async (_, _) =>
        {
            Assert.Null(fixture.Db.Database.CurrentTransaction);
            await fixture.Db.LibraryEntries.ExecuteUpdateAsync(update => update.SetProperty(entry => entry.Status, LibraryStatus.Completed));
            return Output(new RecommendationSuggestion(fixture.Backlog.Id, "Aventura afín."));
        }), fixture.Clock);
        var error = await Assert.ThrowsAsync<RecommendationGenerationException>(() => service.GenerateAsync(fixture.User.Id, op));
        Assert.Equal(RecommendationGenerationFailure.ContextChanged, error.Failure);
        Assert.Empty(await fixture.Db.RecommendationGenerations.ToArrayAsync());

        await fixture.Db.LibraryEntries.ExecuteUpdateAsync(update => update.SetProperty(entry => entry.Status, LibraryStatus.Backlog));
        var valid = Service(fixture.Db, new Provider((_, _) => Task.FromResult(Output(new RecommendationSuggestion(fixture.Backlog.Id, "Aventura afín.")))), fixture.Clock);
        var saved = await valid.GenerateAsync(fixture.User.Id, op);
        await fixture.Db.LibraryEntries.ExecuteUpdateAsync(update => update.SetProperty(entry => entry.Status, LibraryStatus.Completed));
        var read = (await valid.LatestAsync(fixture.User.Id))!;
        Assert.Equal(saved.Id, read.Id);
        Assert.True(read.IsStale);
        Assert.Empty(read.Items);
    }

    [Fact]
    public async Task ExpirationAndChangedPromptMarkTheResultStale()
    {
        await using var fixture = await Fixture.CreateAsync();
        var provider = new Provider((_, _) => Task.FromResult(Output(new RecommendationSuggestion(fixture.Outside.Id, "Aventura afín."))));
        var normal = Service(fixture.Db, provider, fixture.Clock);
        var saved = await normal.GenerateAsync(fixture.User.Id, Guid.NewGuid());
        var changed = Service(fixture.Db, provider, fixture.Clock, new RecommendationOptions { AdditionalInstructions = "Otro criterio" });
        Assert.True((await changed.LatestAsync(fixture.User.Id))!.IsStale);
        fixture.Clock.UtcNow = Now.AddHours(24);
        var expired = (await normal.LatestAsync(fixture.User.Id))!;
        Assert.True(expired.IsStale);
        Assert.Equal(saved.Id, expired.Id);
        Assert.Single(expired.Items);
    }

    [Fact]
    public async Task EmptyOrFailedGenerationDoesNotPersistAnything()
    {
        await using var fixture = await Fixture.CreateAsync();
        var calls = 0;
        var empty = Service(fixture.Db, new Provider((_, _) =>
        {
            calls++;
            return Task.FromResult(Output());
        }), fixture.Clock);
        var operation = Guid.NewGuid();
        var noSuggestions = await Assert.ThrowsAsync<RecommendationGenerationException>(() => empty.GenerateAsync(fixture.User.Id, operation));
        Assert.Equal(RecommendationGenerationFailure.NoSuggestions, noSuggestions.Failure);
        var failed = Service(fixture.Db, new Provider((_, _) => throw new RecommendationProviderException(RecommendationFailure.Timeout)), fixture.Clock);
        await Assert.ThrowsAsync<RecommendationProviderException>(() => failed.GenerateAsync(fixture.User.Id, operation));
        await fixture.Db.Games.ExecuteUpdateAsync(update => update.SetProperty(game => game.MetadataExpiresAt, Now.UtcDateTime));
        var noCandidates = await Assert.ThrowsAsync<RecommendationGenerationException>(() => empty.GenerateAsync(fixture.User.Id, operation));
        Assert.Equal(RecommendationGenerationFailure.NoCandidates, noCandidates.Failure);
        Assert.Equal(1, calls);
        Assert.Empty(await fixture.Db.RecommendationGenerations.ToArrayAsync());
    }

    [RecommendationGenerationMySqlFact]
    public async Task CompetingMySqlRequestsWithTheSameOperationPersistOneGeneration()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_recommendation_generation_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local recommendation generation MySQL schema.");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options;
        await using var first = new AppDbContext(options);
        await using var second = new AppDbContext(options);
        await first.Database.EnsureCreatedAsync();
        var (user, backlog, _) = await SeedAsync(first);
        var clock = new CatalogPersistenceClock { UtcNow = Now };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var bothAtProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var provider = new Provider(async (_, ct) =>
        {
            if (Interlocked.Increment(ref arrived) == 2) bothAtProvider.TrySetResult();
            await bothAtProvider.Task.WaitAsync(ct);
            return Output(new RecommendationSuggestion(backlog.Id, "Aventura afín."));
        });
        var operation = Guid.NewGuid();
        var results = await Task.WhenAll(
            Service(first, provider, clock).GenerateAsync(user.Id, operation, timeout.Token),
            Service(second, provider, clock).GenerateAsync(user.Id, operation, timeout.Token));
        Assert.Equal(results[0].Id, results[1].Id);
        Assert.Single(await first.RecommendationGenerations.ToArrayAsync());
    }

    private static RecommendationResult Output(params RecommendationSuggestion[] items)
        => new(new RecommendationOptions().Model, items);

    private static RecommendationGenerationService Service(AppDbContext db, IRecommendationProvider provider,
        TimeProvider clock, RecommendationOptions? settings = null)
    {
        var options = Options.Create(settings ?? new RecommendationOptions());
        return new(db, new RecommendationContextBuilder(db, options, clock), provider, options, clock);
    }

    private static async Task<(ApplicationUser User, Game Backlog, Game Outside)> SeedAsync(AppDbContext db)
    {
        var user = new ApplicationUser { UserName = "player" };
        var backlog = new Game { Provider = "fake", ExternalId = 1, Name = "Aventura de la biblioteca",
            CoverImageUrl = "javascript:void(0)", Genres = ["Aventura"], CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };
        var outside = new Game { Provider = "fake", ExternalId = 2, Name = "Otra aventura",
            CoverImageUrl = "https://example.test/game.jpg", Genres = ["Aventura"], CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };
        db.AddRange(user, backlog, outside);
        await db.SaveChangesAsync();
        db.LibraryEntries.Add(new LibraryEntry
        {
            UserId = user.Id, GameId = backlog.Id, Status = LibraryStatus.Backlog, AddedAt = Now.UtcDateTime,
            StatusChangedOn = DateOnly.FromDateTime(Now.UtcDateTime), ConcurrencyToken = Guid.NewGuid(),
        });
        await db.SaveChangesAsync();
        return (user, backlog, outside);
    }

    private sealed class Provider(Func<JsonElement, CancellationToken, Task<RecommendationResult>> generate) : IRecommendationProvider
    {
        public Task<RecommendationResult> GenerateAsync(JsonElement context, CancellationToken ct = default) => generate(context, ct);
    }

    private sealed class Fixture(SqliteConnection connection, AppDbContext db, ApplicationUser user, Game backlog, Game outside)
        : IAsyncDisposable
    {
        internal AppDbContext Db => db;
        internal ApplicationUser User => user;
        internal Game Backlog => backlog;
        internal Game Outside => outside;
        internal CatalogPersistenceClock Clock { get; } = new() { UtcNow = Now };

        internal static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (user, backlog, outside) = await SeedAsync(db);
            return new(connection, db, user, backlog, outside);
        }

        public async ValueTask DisposeAsync()
        {
            await db.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}

public sealed class RecommendationGenerationMySqlFactAttribute : FactAttribute
{
    public RecommendationGenerationMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecommendationGenerationTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local recommendation generation MySQL schema.";
    }
}
