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

public sealed class LibraryReportsTests
{
    internal const string MySqlTestConnection = "PLAYTROUGHT_LIBRARY_REPORT_TEST_MYSQL";
    private const string Route = "/api/reports/me/library";

    [Fact]
    public Task OnlyTheOwnersGamesAndVisibleRatingsContributeToEveryFilteredBreakdown()
        => VerifyReportAsync(clock => new GamesApiTestContext(clock: clock));

    [LibraryReportsMySqlFact]
    public async Task MysqlAggregatesDatesAndJsonGenresWithTheSameContract()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_library_report_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL library report schema.");
        var databaseOptions = new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options;
        await using var schema = new AppDbContext(databaseOptions);
        await schema.Database.EnsureCreatedAsync();
        await VerifyReportAsync(clock => new GamesApiTestContext(clock: clock, configure: services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection.ConnectionString));
        }));
    }

    [Theory]
    [InlineData("status=unknown")]
    [InlineData("fromYear=999")]
    [InlineData("toYear=10000")]
    [InlineData("fromYear=2022&toYear=2021")]
    [InlineData("fromYear=abc")]
    public async Task InvalidFiltersReturnBadRequest(string query)
    {
        using var context = new GamesApiTestContext();
        using var owner = await context.AuthenticatedClientAsync();
        using var response = await owner.GetAsync($"{Route}?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task VerifyReportAsync(Func<TimeProvider, GamesApiTestContext> makeContext)
    {
        var clock = new CatalogPersistenceClock { UtcNow = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero) };
        var now = clock.UtcNow.UtcDateTime;
        using var context = makeContext(clock);
        using var guest = context.Factory.CreateClient();
        using var owner = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(user => user.UserName == "games_user_1").Select(user => user.Id).SingleAsync();
        var otherId = await db.Users.Where(user => user.UserName == "games_user_2").Select(user => user.Id).SingleAsync();

        var multiGenre = Game(1, new(2020, 1, 1), ["Aventura", " aventura ", "Acción"]);
        var sameYear = Game(2, new(2020, 12, 31), ["Aventura"]);
        var unknown = Game(3, null, [" ", ""]);
        var expired = Game(4, new(2022, 1, 1), ["Vencido"]);
        expired.MetadataExpiresAt = now;
        var foreign = Game(5, new(2020, 1, 1), ["Ajeno"]);
        db.Games.AddRange(multiGenre, sameYear, unknown, expired, foreign);
        await db.SaveChangesAsync();
        db.LibraryEntries.AddRange(Entry(userId, multiGenre, LibraryStatus.Completed), Entry(userId, sameYear, LibraryStatus.Backlog),
            Entry(userId, unknown, LibraryStatus.Backlog), Entry(userId, expired, LibraryStatus.Playing),
            Entry(otherId, foreign, LibraryStatus.Completed));
        db.Reviews.AddRange(Rating(userId, multiGenre, 4.5m), Rating(userId, sameYear, 1m, hidden: true),
            Rating(userId, foreign, 5m), Rating(otherId, multiGenre, 2m));
        await db.SaveChangesAsync();

        using var denied = await guest.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var response = await owner.GetAsync(Route);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var report = (await response.Content.ReadFromJsonAsync<LibraryReportDto>())!;
        Assert.Equal(4, report.TotalGames);
        Assert.Equal(4, report.ByStatus.Sum(item => item.Count));
        Assert.Equal(2, report.ByStatus.Single(item => item.Status == "backlog").Count);
        Assert.Equal(new LibraryReportYear(2020, 2), Assert.Single(report.ByReleaseYear));
        Assert.Equal(new LibraryReportRating(4.5m, 1), Assert.Single(report.ByRating));
        Assert.Equal(new[] { new LibraryReportGenre("Aventura", 2), new LibraryReportGenre("Acción", 1) }, report.ByGenre);
        Assert.Equal((2, 3, 2), (report.WithoutReleaseYear, report.WithoutRating, report.WithoutGenre));

        var year = await Read(owner, "?fromYear=2020&toYear=2020");
        Assert.Equal(2, year.TotalGames);
        Assert.Equal(new LibraryReportYear(2020, 2), Assert.Single(year.ByReleaseYear));
        Assert.Equal(0, year.WithoutReleaseYear);
        var filtered = await Read(owner, "?status=backlog&fromYear=2020&toYear=2020");
        Assert.Equal(1, filtered.TotalGames);
        Assert.Equal(1, filtered.WithoutRating);
        Assert.Empty(filtered.ByRating);
        Assert.Equal(new LibraryReportGenre("Aventura", 1), Assert.Single(filtered.ByGenre));
        var empty = await Read(owner, "?status=abandoned");
        Assert.Equal(0, empty.TotalGames);
        Assert.All(empty.ByStatus, row => Assert.Equal(0, row.Count));
        var admin = await Read(other, $"?userId={userId}");
        Assert.Equal(1, admin.TotalGames);
        Assert.Equal(new LibraryReportGenre("Ajeno", 1), Assert.Single(admin.ByGenre));
        Assert.Empty(admin.ByRating);

        Game Game(int id, DateOnly? year, List<string> genres)
            => new() { Provider = "fake", ExternalId = id, Name = $"Juego {id}", FirstReleaseDate = year,
                Genres = genres, CreatedAt = now, UpdatedAt = now };
        LibraryEntry Entry(int user, Game game, LibraryStatus status)
            => new() { UserId = user, GameId = game.Id, Status = status, AddedAt = now,
                StatusChangedOn = DateOnly.FromDateTime(now), ConcurrencyToken = Guid.NewGuid() };
        Review Rating(int user, Game game, decimal rating, bool hidden = false)
            => new() { UserId = user, GameId = game.Id, Rating = rating, HiddenByModeration = hidden,
                Text = "Reseña privada", CreatedAt = now, ConcurrencyToken = Guid.NewGuid() };
    }

    private static async Task<LibraryReportDto> Read(HttpClient client, string query)
        => (await client.GetFromJsonAsync<LibraryReportDto>(Route + query))!;
}

public sealed class LibraryReportsMySqlFactAttribute : FactAttribute
{
    public LibraryReportsMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LibraryReportsTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local library report MySQL schema.";
    }
}
