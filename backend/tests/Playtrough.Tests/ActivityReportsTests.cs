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

public sealed class ActivityReportsTests
{
    internal const string MySqlConnection = "PLAYTROUGHT_ACTIVITY_REPORT_TEST_MYSQL";
    private const string Route = "/api/reports/me/activity";

    [Fact]
    public Task CountsOnlyCanonicalEventsAndPreservesDeletedReviewsAcrossYearBoundaries()
        => VerifyAsync(clock => new GamesApiTestContext(clock: clock));

    [ActivityReportsMySqlFact]
    public async Task MySqlGroupsEffectiveDatesAndUtcReviewPublications()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_activity_report_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL activity report schema.");
        await using var schema = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options);
        await schema.Database.EnsureCreatedAsync();
        await VerifyAsync(clock => new GamesApiTestContext(clock: clock, configure: services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection.ConnectionString));
        }));
    }

    [Theory]
    [InlineData("from=2026-02-01&to=2026-01-01")]
    [InlineData("from=2020-01-01")]
    [InlineData("to=2026-02-02")]
    [InlineData("to=invalid")]
    public async Task RejectsInvalidRanges(string query)
    {
        using var context = new GamesApiTestContext(clock: Clock());
        using var player = await context.AuthenticatedClientAsync();
        using var response = await player.GetAsync($"{Route}?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static CatalogPersistenceClock Clock()
        => new() { UtcNow = new(2026, 2, 1, 1, 0, 0, TimeSpan.Zero) };

    private static async Task VerifyAsync(Func<CatalogPersistenceClock, GamesApiTestContext> create)
    {
        var clock = Clock();
        using var context = create(clock);
        using var player = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync("Admin");
        using var guest = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(row => row.UserName == "games_user_1").Select(row => row.Id).SingleAsync();
        var game = new Game { Provider = "fake", ExternalId = 1, Name = "Aventura", CreatedAt = clock.UtcNow.UtcDateTime,
            UpdatedAt = clock.UtcNow.UtcDateTime };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        var events = new[]
        {
            Entry(new(2025, 12, 30), LibraryEventType.Added), Entry(new(2026, 1, 1), LibraryEventType.StatusChanged),
            Entry(new(2026, 1, 2), LibraryEventType.Removed), Entry(new(2026, 1, 3), LibraryEventType.StatusChanged),
        };
        db.LibraryEvents.AddRange(events);
        await db.SaveChangesAsync();
        db.TimelineEntries.Add(new TimelineEntry
        {
            UserId = userId, GameId = game.Id, Type = TimelineEntryType.Added, LibraryEventId = events[0].Id,
            OccurredOn = events[0].OccurredOn, RecordedAt = events[0].RecordedAt, ToStatus = LibraryStatus.Playing,
        });
        await db.SaveChangesAsync();

        var review = $"/api/games/{game.Id}/reviews/me";
        clock.UtcNow = new(2025, 12, 31, 23, 59, 59, TimeSpan.Zero);
        using var created = await player.PutAsJsonAsync(review, new { rating = 5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        clock.UtcNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var edited = await player.PutAsJsonAsync(review, new { rating = 4 });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        using var deleted = await player.DeleteAsync(review);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        using var recreated = await player.PutAsJsonAsync(review, new { rating = 4.5m });
        Assert.Equal(HttpStatusCode.Created, recreated.StatusCode);
        clock.UtcNow = Clock().UtcNow;

        using var forbidden = await guest.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, forbidden.StatusCode);
        const string query = "?from=2025-12-30&to=2026-01-03";
        var report = (await player.GetFromJsonAsync<ActivityReportDto>(Route + query))!;
        Assert.Equal((4, 1, 3), (report.ActiveDays, report.EndingStreak, report.LongestStreak));
        Assert.Equal(new[] { new ActivityReportMonth(new(2025, 12, 1), 1, 1), new ActivityReportMonth(new(2026, 1, 1), 2, 1) }, report.Months);
        Assert.Equal(2, await db.ReviewPublicationEvents.CountAsync());
        var privateReport = (await other.GetFromJsonAsync<ActivityReportDto>($"{Route}{query}&userId={userId}"))!;
        Assert.Equal(0, privateReport.ActiveDays);
        var defaults = (await player.GetFromJsonAsync<ActivityReportDto>(Route))!;
        Assert.Equal(90, defaults.To.DayNumber - defaults.From.DayNumber + 1);
        Assert.Equal(new ActivityReportMonth(new(2026, 2, 1), 0, 0), defaults.Months[^1]);
        Assert.Equal(0, defaults.EndingStreak);

        LibraryEvent Entry(DateOnly day, LibraryEventType type) => new()
        {
            UserId = userId, GameId = game.Id, Type = type, OccurredOn = day, RecordedAt = clock.UtcNow.UtcDateTime,
            ToStatus = LibraryStatus.Playing,
        };
    }
}

public sealed class ActivityReportsMySqlFactAttribute : FactAttribute
{
    public ActivityReportsMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ActivityReportsTests.MySqlConnection)))
            Skip = "Requires a dedicated local MySQL activity report schema.";
    }
}
