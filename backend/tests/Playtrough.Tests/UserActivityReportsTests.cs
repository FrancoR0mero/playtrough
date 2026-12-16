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

public sealed class UserActivityReportsTests
{
    internal const string MySqlConnection = "PLAYTROUGHT_USER_ACTIVITY_TEST_MYSQL";
    private const string Route = "/api/admin/reports/users";

    [Fact]
    public Task OnlyAdminCanReadUniqueUsersAndRegistrationsInUtc()
        => VerifyAsync(clock => new GamesApiTestContext(clock: clock));

    [UserActivityReportsMySqlFact]
    public async Task MySqlDeduplicatesActionsInSqlAcrossSourcesAndMonths()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_user_activity_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL user activity schema.");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options;
        await using var schema = new AppDbContext(options);
        await schema.Database.EnsureCreatedAsync();
        await VerifyAsync(clock => new GamesApiTestContext(clock: clock, configure: services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(builder => builder.UseMySQL(connection.ConnectionString));
        }));
    }

    private static async Task VerifyAsync(Func<TimeProvider, GamesApiTestContext> create)
    {
        var clock = new CatalogPersistenceClock { UtcNow = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero) };
        using var context = create(clock);
        using var guest = context.Factory.CreateClient();
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var user = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var accounts = await db.Users.Where(item => item.UserName!.StartsWith("games_user_"))
            .OrderBy(item => item.UserName).ToArrayAsync();
        var december = new DateTime(2025, 12, 31, 23, 59, 59, DateTimeKind.Utc);
        var january = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        accounts[0].CreatedAt = december;
        accounts[1].CreatedAt = january;
        accounts[2].CreatedAt = december.AddMonths(-1);
        var game = new Game { ExternalId = 1, Provider = "fake", Name = "Aventura", CreatedAt = december, UpdatedAt = december };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        var events = new[]
        {
            Change(accounts[1].Id, december, LibraryEventType.Added),
            Change(accounts[1].Id, december, LibraryEventType.StatusChanged),
            Change(accounts[1].Id, january, LibraryEventType.StatusChanged),
            Change(accounts[2].Id, december, LibraryEventType.Removed),
            Change(accounts[0].Id, january.AddDays(1), LibraryEventType.Added),
        };
        db.LibraryEvents.AddRange(events);
        db.ReviewPublicationEvents.AddRange(
            new ReviewPublicationEvent { ReviewId = 10, UserId = accounts[1].Id, RecordedAt = december },
            new ReviewPublicationEvent { ReviewId = 11, UserId = accounts[2].Id, RecordedAt = january });
        await db.SaveChangesAsync();

        using var noSession = await guest.GetAsync(Route);
        using var deniedUser = await user.GetAsync(Route);
        using var deniedModerator = await moderator.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedUser.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedModerator.StatusCode);
        using var invalid = await admin.GetAsync($"{Route}?from=2024-01-01&to=2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var response = await admin.GetAsync($"{Route}?from=2025-12-31&to=2026-01-01");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var report = (await response.Content.ReadFromJsonAsync<UserActivityReportDto>())!;
        Assert.Equal(2, report.Registrations);
        Assert.Equal(2, report.ActiveUsers);
        Assert.Equal(new[] { new UserActivityReportMonth(new(2025, 12, 1), 1, 1),
            new UserActivityReportMonth(new(2026, 1, 1), 1, 2) }, report.Months);
        var wider = (await admin.GetFromJsonAsync<UserActivityReportDto>($"{Route}?from=2025-12-31&to=2026-02-01"))!;
        Assert.Equal(3, wider.ActiveUsers);
        Assert.Equal(new UserActivityReportMonth(new(2026, 2, 1), 0, 0), wider.Months[^1]);

        LibraryEvent Change(int userId, DateTime utc, LibraryEventType type) => new()
        {
            UserId = userId, GameId = game.Id, Type = type, RecordedAt = utc,
            OccurredOn = DateOnly.FromDateTime(utc.AddDays(-10)), ToStatus = LibraryStatus.Playing,
        };
    }
}

public sealed class UserActivityReportsMySqlFactAttribute : FactAttribute
{
    public UserActivityReportsMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(UserActivityReportsTests.MySqlConnection)))
            Skip = "Requires a dedicated local MySQL user activity report schema.";
    }
}
