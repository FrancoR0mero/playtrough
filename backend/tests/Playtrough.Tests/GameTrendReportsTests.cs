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

public sealed class GameTrendReportsTests
{
    [Fact]
    public Task ComparesDistinctPublicLibraryAddsAcrossEqualPeriods()
        => VerifyAsync(null);

    [OutcomeReportsMySqlFact]
    public async Task MySqlCountsTheSameLibraryAdditions()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(OutcomeReportsMySqlFactAttribute.Variable));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_outcome_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local outcomes schema.");
        connection.Database += "_trending";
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
        using var app = new GamesApiTestContext(clock: new CatalogPersistenceClock { UtcNow = Day(2, 10).AddHours(12) }, configure: configure);
        using var viewer = await app.AuthenticatedClientAsync();
        using var second = await app.AuthenticatedClientAsync();
        using var third = await app.AuthenticatedClientAsync();
        using var privateAccount = await app.AuthenticatedClientAsync();
        using var blocked = await app.AuthenticatedClientAsync();
        using var guest = app.Factory.CreateClient();
        await using var scope = app.Factory.Services.CreateAsyncScope();
        await SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());

        const string path = "/api/reports/games/trending";
        const string period = "from=2026-02-01&to=2026-02-10";
        using var unauthorized = await guest.GetAsync(path);
        using var unauthorizedExport = await guest.GetAsync(path + "/export?format=csv");
        using var invalid = await viewer.GetAsync(path + "?from=1970-01-01&to=1970-01-02");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedExport.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var defaults = (await viewer.GetFromJsonAsync<GameTrendsReportDto>(path))!;
        Assert.Equal(new DateOnly(2026, 1, 12), defaults.From);
        Assert.Equal(new DateOnly(2025, 12, 13), defaults.PreviousFrom);
        Assert.Equal(new DateOnly(2026, 1, 11), defaults.PreviousTo);

        var trends = (await viewer.GetFromJsonAsync<GameTrendsReportDto>($"{path}?{period}"))!;
        Assert.Equal(new DateOnly(2026, 1, 22), trends.PreviousFrom);
        Assert.Equal(new DateOnly(2026, 1, 31), trends.PreviousTo);
        Assert.Equal(new[] { ("Ruta Boreal", 2, 1), ("Faro de Cobre", 1, 0), ("Ecos del Puerto", 1, 2) },
            trends.Games.Select(item => (item.Game, item.CurrentAdds, item.PreviousAdds)));
        var empty = (await viewer.GetFromJsonAsync<GameTrendsReportDto>($"{path}?from=2026-02-04&to=2026-02-04"))!;
        Assert.Empty(empty.Games);

        using var csv = await viewer.GetAsync($"{path}/export?format=csv&{period}");
        using var pdf = await viewer.GetAsync($"{path}/export?format=pdf&{period}");
        csv.EnsureSuccessStatusCode();
        pdf.EnsureSuccessStatusCode();
        var exported = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Juegos en tendencia", exported);
        Assert.Contains("2026-01-22 a 2026-01-31", exported);
        Assert.DoesNotContain("Solo privado", exported);
        Assert.True((await pdf.Content.ReadAsByteArrayAsync()).AsSpan().StartsWith("%PDF"u8));
    }

    internal static async Task SeedAsync(AppDbContext db)
    {
        var users = await db.Users.Where(user => user.UserName!.StartsWith("games_user_"))
            .OrderBy(user => user.UserName).ToArrayAsync();
        users[3].HistoryVisibility = Visibility.Private;
        db.UserBlocks.Add(new UserBlock { BlockerId = users[4].Id, BlockedId = users[0].Id });
        var games = new[] { "Ruta Boreal", "Ecos del Puerto", "Faro de Cobre", "Solo privado", "Período anterior" }
            .Select((name, index) => new Game { Provider = "fixture", ExternalId = index + 1, Name = name, Slug = $"juego-{index}" })
            .ToArray();
        db.Games.AddRange(games);
        await db.SaveChangesAsync();

        db.LibraryEvents.AddRange(
            Event(0, 0, Day(1, 22)), Event(0, 0, Day(1, 27)),
            Event(0, 0, Day(2, 2)), Event(0, 0, Day(2, 3), LibraryEventType.Removed), Event(0, 0, Day(2, 6)),
            Event(1, 0, Day(2, 10).AddHours(11), effective: Day(1, 15)),
            Event(2, 0, Day(2, 10).AddHours(13)),
            Event(2, 1, Day(2, 1)), Event(1, 1, Day(1, 23)), Event(2, 1, Day(1, 31).AddHours(23)),
            Event(2, 2, Day(2, 3)), Event(1, 2, Day(1, 21).AddHours(23)),
            Event(0, 2, Day(2, 5), LibraryEventType.StatusChanged), Event(0, 2, Day(1, 30), LibraryEventType.StatusChanged),
            Event(3, 3, Day(2, 7)), Event(4, 3, Day(2, 7)), Event(1, 4, Day(1, 29)));
        await db.SaveChangesAsync();

        LibraryEvent Event(int user, int game, DateTime recorded,
            LibraryEventType type = LibraryEventType.Added, DateTime? effective = null)
            => new() { UserId = users[user].Id, GameId = games[game].Id, Type = type, RecordedAt = recorded,
                OccurredOn = DateOnly.FromDateTime(effective ?? recorded) };
    }

    private static DateTime Day(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);
}
