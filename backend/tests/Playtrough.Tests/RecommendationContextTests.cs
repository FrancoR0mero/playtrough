using System.Security.Cryptography;
using System.Text;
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

public sealed class RecommendationContextTests
{
    internal const string MySqlTestConnection = "PLAYTROUGHT_RECOMMENDATION_TEST_MYSQL";
    private static readonly DateTimeOffset Now = new(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ContextUsesOnlyOwnVisibleSignalsAndChoosesRelevantTitlesInsideAndOutsideTheBacklog()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await VerifyPersonalizationAsync(db);
    }

    [RecommendationContextMySqlFact]
    public async Task MySqlBuildsTheSameContextWithLocalCatalogAndLibraryQueries()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_recommendation_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL schema named playtrought_recommendation_test_*.");
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options);
        await db.Database.EnsureCreatedAsync();
        await VerifyPersonalizationAsync(db);
    }

    [Fact]
    public async Task EmptyLibraryUsesGeneralCatalogAndAcceptsMissingGenresAndAnEmptyCatalog()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var owner = await AddUserAsync(db, "player");
        var builder = CreateBuilder(db);
        var empty = await builder.BuildAsync(owner.Id);
        Assert.True(empty.LimitedContext);
        Assert.Empty(empty.CandidateIds);

        var title = Game(1, "Compatible sin género", 9);
        var placeholder = Game(2, "Juego #2", 1000, "Aventura");
        var expired = Game(3, "Metadatos vencidos", 1000, "Aventura");
        expired.MetadataExpiresAt = Now.UtcDateTime;
        db.Games.AddRange(title, placeholder, expired);
        await db.SaveChangesAsync();
        var general = await builder.BuildAsync(owner.Id);
        Assert.True(general.LimitedContext);
        Assert.Equal(title.Id, Assert.Single(general.CandidateIds));
        var candidate = Assert.Single(general.Payload.GetProperty("candidates").EnumerateArray());
        Assert.Empty(candidate.GetProperty("genres").EnumerateArray());
        Assert.False(candidate.GetProperty("inBacklog").GetBoolean());
        Assert.NotEqual(empty.Hash, general.Hash);
    }

    [Fact]
    public async Task FeedbackBoostsRelatedGenresAndOnlyDemotesTheExactDislikedGame()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var owner = await AddUserAsync(db, "owner");
        var other = await AddUserAsync(db, "other");
        var helpful = Game(1, "Rol que sirvió", 0, "RPG");
        var related = Game(2, "Rol nuevo", 1, "rpg");
        var disliked = Game(3, "Aventura que no sirvió", 1000, "Aventura");
        var sameGenre = Game(4, "Otra aventura", 100, "Aventura");
        var popular = Game(5, "Deportes populares", 500, "Deportes");
        var alternatives = Enumerable.Range(6, 3).Select(id => Game(id, $"Juego de estrategia {id}", 10, "Estrategia")).ToArray();
        db.Games.AddRange([helpful, related, disliked, sameGenre, popular, .. alternatives]);
        await db.SaveChangesAsync();
        db.RecommendationGenerations.AddRange(
            Feedback(owner, helpful, true, Now.AddDays(-2)),
            Feedback(owner, helpful, true, Now.AddDays(-1)),
            Feedback(owner, disliked, true, Now.AddDays(-1)),
            Feedback(owner, disliked, false, Now),
            Feedback(other, popular, true, Now));
        await db.SaveChangesAsync();

        var builder = CreateBuilder(db);
        var context = await builder.BuildAsync(owner.Id, excludedFromGeneration: new HashSet<int>());
        Assert.False(context.LimitedContext);
        Assert.Equal("rpg", Assert.Single(context.Payload.GetProperty("preferredGenres").EnumerateArray()).GetString());

        var (payload, candidates) = context.GenerationInput!;
        Assert.Equal(related.Id, candidates[0]);
        Assert.Contains(sameGenre.Id, candidates);
        Assert.Contains(popular.Id, candidates);
        Assert.DoesNotContain(disliked.Id, candidates);
        var affinities = payload.GetProperty("candidates").EnumerateArray().ToDictionary(
            item => item.GetProperty("gameId").GetInt32(), item => item.GetProperty("helpfulGenreMatches").GetInt32());
        Assert.Equal(1, affinities[related.Id]);
        Assert.Equal(0, affinities[popular.Id]);

        var regenerated = await builder.BuildAsync(owner.Id,
            excludedFromGeneration: new HashSet<int> { helpful.Id, related.Id, popular.Id });
        var fallback = regenerated.GenerationInput!.CandidateIds;
        Assert.Equal(context.Hash, regenerated.Hash);
        Assert.Equal(5, fallback.Count);
        Assert.Equal(disliked.Id, fallback[^1]);
        Assert.DoesNotContain(related.Id, fallback);
    }

    [Fact]
    public async Task LargeLibrariesAreBoundedAndContextFitsTheProviderByteBudget()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var owner = await AddUserAsync(db, "player");
        var heavyName = string.Concat(Enumerable.Repeat("🎮", 120));
        var backlog = Enumerable.Range(1, 35)
            .Select(id => Game(id, $"{heavyName} {id}", 0, "Aventura")).ToArray();
        var catalog = Enumerable.Range(36, 10)
            .Select(id => Game(id, $"{heavyName} {id}", 0, "Aventura")).ToArray();
        db.Games.AddRange(backlog.Concat(catalog));
        await db.SaveChangesAsync();
        db.LibraryEntries.AddRange(backlog.Select(game => Entry(owner, game, LibraryStatus.Backlog)));
        await db.SaveChangesAsync();

        var usual = await CreateBuilder(db).BuildAsync(owner.Id);
        Assert.Equal(12, usual.CandidateIds.Count);
        Assert.Equal(12, usual.CandidateIds.Distinct().Count());
        Assert.Equal(6, usual.CandidateIds.Intersect(backlog.Select(game => game.Id)).Count());
        var compact = await CreateBuilder(db, 1024).BuildAsync(owner.Id);
        Assert.NotEmpty(compact.CandidateIds);
        Assert.InRange(Encoding.UTF8.GetByteCount(compact.Payload.GetRawText()), 1, 1024);
        var title = Assert.Single(compact.Payload.GetProperty("candidates").EnumerateArray());
        Assert.Equal(64, title.GetProperty("name").GetString()!.EnumerateRunes().Count());
        Assert.Equal(compact.Hash, (await CreateBuilder(db, 1024).BuildAsync(owner.Id)).Hash);
    }

    private static async Task VerifyPersonalizationAsync(AppDbContext db)
    {
        var owner = await AddUserAsync(db, "owner");
        var other = await AddUserAsync(db, "other");
        var finished = Game(1, "Aventura terminada", 0, " Aventura ", "AVENTURA");
        var backlog = Game(2, "Aventura del backlog", 0, "Aventura");
        var outside = Game(3, "Aventura nueva", 1, "Aventura");
        var favorite = Game(4, "Rol favorito", 0, "RPG");
        var related = Game(5, "Rol nuevo", 1, "rpg");
        var irrelevant = Game(6, "Deportes populares", 500, "Deportes");
        var dropped = Game(7, "Aventura abandonada", 200, "Aventura");
        var otherBacklog = Game(8, "Señal privada de otra cuenta", 0, "Otro");
        db.Games.AddRange(finished, backlog, outside, favorite, related, irrelevant, dropped, otherBacklog);
        await db.SaveChangesAsync();
        db.LibraryEntries.AddRange(Entry(owner, finished, LibraryStatus.Completed), Entry(owner, backlog, LibraryStatus.Backlog),
            Entry(owner, dropped, LibraryStatus.Abandoned), Entry(other, otherBacklog, LibraryStatus.Backlog));
        var visible = Review(owner, favorite, 4.5m, "Texto personal visible");
        var hidden = Review(owner, irrelevant, 5m, "Texto oculto", hidden: true);
        db.Reviews.AddRange(visible, hidden, Review(other, otherBacklog, 5m, "Reseña de otra cuenta"));
        await db.SaveChangesAsync();

        var builder = CreateBuilder(db);
        var context = await builder.BuildAsync(owner.Id);
        Assert.False(context.LimitedContext);
        Assert.Equal(2, context.Version);
        Assert.Equal(new[] { backlog.Id, related.Id, outside.Id }, context.CandidateIds);
        Assert.Equal(new[] { "rpg", "aventura" },
            context.Payload.GetProperty("preferredGenres").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(finished.Id, Assert.Single(context.Payload.GetProperty("finished").EnumerateArray()).GetProperty("gameId").GetInt32());
        var rating = Assert.Single(context.Payload.GetProperty("favorites").EnumerateArray());
        Assert.Equal(favorite.Id, rating.GetProperty("gameId").GetInt32());
        Assert.Equal(4.5m, rating.GetProperty("rating").GetDecimal());
        var raw = context.Payload.GetRawText();
        Assert.DoesNotContain("Texto personal visible", raw);
        Assert.DoesNotContain("Texto oculto", raw);
        Assert.DoesNotContain("Señal privada", raw);
        Assert.DoesNotContain("example.test", raw);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))), context.Hash);
        Assert.Equal(context.Hash, (await builder.BuildAsync(owner.Id)).Hash);

        visible.Text = "Texto cambiado que no se envía";
        hidden.Rating = 4m;
        otherBacklog.Genres = ["Sigue siendo ajeno"];
        await db.SaveChangesAsync();
        Assert.Equal(context.Hash, (await builder.BuildAsync(owner.Id)).Hash);

        visible.Rating = 3.5m;
        await db.SaveChangesAsync();
        var changed = await builder.BuildAsync(owner.Id);
        Assert.NotEqual(context.Hash, changed.Hash);
        Assert.DoesNotContain(related.Id, changed.CandidateIds);
    }

    private static RecommendationContextBuilder CreateBuilder(AppDbContext db, int maxBytes = 16384)
        => new(db, Options.Create(new RecommendationOptions { MaxContextBytes = maxBytes }),
            new CatalogPersistenceClock { UtcNow = Now });

    private static RecommendationGeneration Feedback(ApplicationUser user, Game game, bool helpful, DateTimeOffset createdAt)
        => new()
        {
            UserId = user.Id, OperationId = Guid.NewGuid(), ContextVersion = 1, ContextHash = "fixture",
            Provider = "gemini", Model = "gemini-fixture", PromptVersion = "fixture",
            CreatedAt = createdAt.UtcDateTime, ExpiresAt = createdAt.UtcDateTime.AddHours(24),
            Items = { new RecommendationItem { GameId = game.Id, Reason = "Motivo", IsHelpful = helpful } },
        };

    private static Game Game(int externalId, string name, int ratings, params string[] genres)
        => new() { ExternalId = externalId, Provider = "fake", Name = name, Genres = genres.ToList(), RatingCount = ratings,
            CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };

    private static async Task<ApplicationUser> AddUserAsync(AppDbContext db, string name)
    {
        var user = new ApplicationUser { UserName = name, Email = $"{name}@example.test" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static LibraryEntry Entry(ApplicationUser user, Game game, LibraryStatus status)
        => new() { UserId = user.Id, GameId = game.Id, Status = status, AddedAt = Now.UtcDateTime,
            StatusChangedOn = DateOnly.FromDateTime(Now.UtcDateTime), ConcurrencyToken = Guid.NewGuid() };

    private static Review Review(ApplicationUser user, Game game, decimal rating, string text, bool hidden = false)
        => new() { UserId = user.Id, GameId = game.Id, Rating = rating, Text = text, HiddenByModeration = hidden,
            CreatedAt = Now.UtcDateTime, ConcurrencyToken = Guid.NewGuid() };
}

public sealed class RecommendationContextMySqlFactAttribute : FactAttribute
{
    public RecommendationContextMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecommendationContextTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local recommendation MySQL schema.";
    }
}
