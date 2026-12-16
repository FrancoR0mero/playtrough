using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class ReviewEngagementReportsTests
{
    [Fact]
    public Task ReportsRankVisibleReviewsWithReactionsFromBothSurfacesAndLinkedComments()
        => VerifyAsync(null);

    [OutcomeReportsMySqlFact]
    public async Task MySqlRanksAndAggregatesWithTheSameContract()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(OutcomeReportsMySqlFactAttribute.Variable));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_outcome_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local outcomes schema.");
        connection.Database += "_reviews";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options;
        await using var schema = new AppDbContext(options);
        await schema.Database.EnsureCreatedAsync();
        await VerifyAsync(services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(builder => builder.UseMySQL(connection.ConnectionString));
        });
    }

    private static async Task VerifyAsync(Action<IServiceCollection>? configure)
    {
        using var app = new GamesApiTestContext(clock: new CatalogPersistenceClock { UtcNow = Day(2, 10) }, configure: configure);
        using var owner = await app.AuthenticatedClientAsync();
        using var admin = await app.AuthenticatedClientAsync("Admin");
        using var privateOwner = await app.AuthenticatedClientAsync();
        using var blockedOwner = await app.AuthenticatedClientAsync();
        using var guest = app.Factory.CreateClient();
        await using var scope = app.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SeedAsync(db);

        const string mine = "/api/reports/me/reviews";
        const string global = "/api/reports/reviews";
        using var unauthenticated = await guest.GetAsync(mine);
        using var denied = await guest.GetAsync(global);
        using var deniedDownload = await guest.GetAsync(global + "/export?format=csv");
        using var invalid = await owner.GetAsync(global + "?from=2026-01-31&to=2026-01-01");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedDownload.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var personal = (await owner.GetFromJsonAsync<ReviewEngagementReportDto>(mine))!;
        Assert.Null(personal.From);
        Assert.Null(personal.To);
        Assert.Equal(new ReviewEngagementTotals(3, 12, 7, 71), personal.Totals);
        Assert.Equal("Aventura", personal.ByLikes[0].Game);
        Assert.Equal("Ritmo", personal.ByDislikes[0].Game);
        Assert.Equal("Ritmo", personal.ByComments[0].Game);
        Assert.All(personal.ByLikes, row => Assert.Equal("games_user_1", row.Username));
        Assert.Equal(new ReviewEngagementTotals(1, 100, 0, 0),
            (await privateOwner.GetFromJsonAsync<ReviewEngagementReportDto>(mine))!.Totals);

        var community = (await owner.GetFromJsonAsync<ReviewEngagementReportDto>(global))!;
        Assert.Equal(new ReviewEngagementTotals(5, 230, 11, 11), community.Totals);
        Assert.Equal(("games_user_4", 200), (community.ByLikes[0].Username, community.ByLikes[0].Likes));
        Assert.DoesNotContain(community.ByLikes, row => row.Username == "games_user_3");

        var platform = (await admin.GetFromJsonAsync<ReviewEngagementReportDto>(global))!;
        Assert.Equal(new ReviewEngagementTotals(4, 30, 11, 11), platform.Totals);
        var leader = platform.ByLikes[0];
        Assert.Equal(("Aventura", "games_user_1", 13, 3, 3),
            (leader.Game, leader.Username, leader.Likes, leader.Dislikes, leader.Comments));
        Assert.NotNull(leader.EntryId);
        var strategy = Assert.Single(platform.ByLikes, row => row.Game == "Estrategia");
        Assert.Equal("https://example.invalid/strategy.jpg", strategy.CoverUrl);
        Assert.Equal(10, strategy.Likes);
        Assert.Null(strategy.EntryId);
        Assert.Null(platform.ByDislikes[0].CoverUrl);
        Assert.Equal("Rompecabezas", platform.ByComments[0].Game);
        Assert.NotNull(platform.ByComments[0].EntryId);
        Assert.Equal("Ritmo", platform.ByDislikes[0].Game);
        Assert.Null(platform.ByDislikes[0].EntryId);
        Assert.Equal(5, platform.ByDislikes[0].Dislikes);
        Assert.Equal(4, Assert.Single(platform.ByLikes, row => row.Game == "Ritmo").Likes);
        Assert.Equal(0, platform.ByDislikes[0].Comments);

        const string january = "from=2026-01-01&to=2026-01-31";
        var filtered = (await admin.GetFromJsonAsync<ReviewEngagementReportDto>($"{global}?{january}"))!;
        Assert.Equal(new DateOnly(2026, 1, 1), filtered.From);
        Assert.Equal(new ReviewEngagementTotals(3, 20, 10, 11), filtered.Totals);
        Assert.Equal("Aventura", filtered.ByLikes[0].Game);
        var empty = (await owner.GetFromJsonAsync<ReviewEngagementReportDto>($"{mine}?from=2026-02-01&to=2026-02-02"))!;
        Assert.Equal(new ReviewEngagementTotals(0, 0, 0, 0), empty.Totals);
        Assert.Empty(empty.ByLikes);

        using var csv = await owner.GetAsync($"{global}/export?format=csv&{january}");
        using var pdf = await owner.GetAsync($"{mine}/export?format=pdf");
        csv.EnsureSuccessStatusCode();
        pdf.EnsureSuccessStatusCode();
        var exported = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Aventura", exported);
        Assert.Contains("Más comentarios", exported);
        Assert.DoesNotContain("Resumen", exported);
        Assert.DoesNotContain("games_user_3", exported);
        Assert.True((await pdf.Content.ReadAsByteArrayAsync()).AsSpan().StartsWith("%PDF"u8));

        var longName = new string('R', 300);
        await db.Games.Where(game => game.Name == "Ritmo").ExecuteUpdateAsync(setters => setters.SetProperty(game => game.Name, longName));
        using var longTitle = await admin.GetAsync($"{global}/export?format=csv&{january}");
        longTitle.EnsureSuccessStatusCode();
        var longExport = await longTitle.Content.ReadAsStringAsync();
        Assert.Contains(new string('R', 255) + "…", longExport);
        Assert.Contains("ID de reseña", longExport);
    }

    internal static async Task SeedAsync(AppDbContext db)
    {
        var users = await db.Users.OrderBy(user => user.UserName).ToArrayAsync();
        var owner = users.Single(user => user.UserName == "games_user_1");
        var admin = users.Single(user => user.UserName == "games_user_2");
        var privateOwner = users.Single(user => user.UserName == "games_user_3");
        var blockedOwner = users.Single(user => user.UserName == "games_user_4");
        privateOwner.ProfileVisibility = Visibility.Private;
        privateOwner.HistoryVisibility = Visibility.Private;
        db.UserBlocks.Add(new UserBlock { BlockerId = admin.Id, BlockedId = blockedOwner.Id });
        var games = new[] { "Aventura", "Rompecabezas", "Estrategia", "Ritmo", "Oculta" }
            .Select((name, index) => new Game { Provider = "fixture", ExternalId = index + 1, Name = name, Slug = name.ToLowerInvariant() })
            .ToArray();
        games[2].CoverImageUrl = "https://example.invalid/strategy.jpg";
        db.Games.AddRange(games);
        await db.SaveChangesAsync();

        var adventure = Review(owner, games[0], Day(1, 5), 6, 2);
        var puzzle = Review(owner, games[1], Day(1, 20), 2, 0);
        var rhythm = Review(owner, games[3], Day(1, 21), 4, 5);
        var strategy = Review(admin, games[2], Day(1, 1).AddDays(-1), 10, 1);
        var moderated = Review(owner, games[4], Day(1, 15), 120, 0);
        moderated.HiddenByModeration = true;
        db.Reviews.AddRange(adventure, puzzle, rhythm, strategy, moderated,
            Review(privateOwner, games[0], Day(1, 10), 100, 0), Review(blockedOwner, games[0], Day(1, 11), 200, 0));
        db.TimelineEntries.AddRange(Publication(adventure, 3, likes: 7, dislikes: 1),
            Publication(puzzle, 8, likes: 1, dislikes: 2), Publication(rhythm, 60, likes: 500, dislikes: 500, hidden: true));
        await db.SaveChangesAsync();
    }

    private static DateTime Day(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);
    private static Review Review(ApplicationUser user, Game game, DateTime at, int likes, int dislikes)
        => new() { UserId = user.Id, GameId = game.Id, Rating = 4m, Text = "Reseña de prueba", CreatedAt = at,
            LikeCount = likes, DislikeCount = dislikes };

    private static TimelineEntry Publication(Review review, int comments, int likes, int dislikes, bool hidden = false)
        => new() { UserId = review.UserId, GameId = review.GameId, Review = review, Type = TimelineEntryType.Reviewed,
            OccurredOn = DateOnly.FromDateTime(review.CreatedAt), RecordedAt = review.CreatedAt, CommentCount = comments,
            LikeCount = likes, DislikeCount = dislikes, IsHidden = hidden };
}
