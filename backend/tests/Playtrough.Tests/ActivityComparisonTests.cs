using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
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

public sealed class ActivityComparisonTests
{
    internal const string MySqlConnection = "PLAYTROUGHT_ACTIVITY_COMPARISON_TEST_MYSQL";
    private const string Route = "/api/reports/me/activity/comparison";

    [Fact]
    public Task ComparesTheOwnersHistoryAndEnforcesTheBenefitWithTheSameJwt()
        => VerifyAsync(clock => new GamesApiTestContext(clock: clock));

    [ActivityComparisonMySqlFact]
    public async Task MySqlUsesTheSameAggregatesForBothWindows()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_activity_comparison_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL activity comparison schema.");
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
        var clock = new CatalogPersistenceClock { UtcNow = new(2026, 2, 6, 12, 0, 0, TimeSpan.Zero) };
        var expires = clock.UtcNow.AddMinutes(10);
        using var context = create(clock);
        using var owner = await context.AuthenticatedClientAsync();
        using var free = await context.AuthenticatedClientAsync("Admin");
        using var guest = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = await db.Users.Where(user => user.UserName!.StartsWith("games_user_"))
            .OrderBy(user => user.UserName).Select(user => user.Id).ToArrayAsync();
        var game = new Game { ExternalId = 1, Provider = "fixture", Name = "Aventura",
            CreatedAt = clock.UtcNow.UtcDateTime, UpdatedAt = clock.UtcNow.UtcDateTime };
        db.Games.Add(game);
        db.UserSubscriptions.Add(new UserSubscription
        {
            UserId = users[0], PlanId = 2, Status = UserSubscriptionStatus.Canceled, PaidThrough = expires.UtcDateTime,
        });
        await db.SaveChangesAsync();
        db.LibraryEvents.AddRange(Change(users[0], new(2026, 1, 30), LibraryEventType.Added),
            Change(users[0], new(2026, 2, 2), LibraryEventType.StatusChanged),
            Change(users[0], new(2026, 2, 3), LibraryEventType.Removed),
            Change(users[1], new(2026, 2, 3), LibraryEventType.Added));
        db.ReviewPublicationEvents.AddRange(
            new ReviewPublicationEvent { ReviewId = 1, UserId = users[0], RecordedAt = new(2026, 1, 31, 23, 59, 59, DateTimeKind.Utc) },
            new ReviewPublicationEvent { ReviewId = 2, UserId = users[0], RecordedAt = new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc) },
            new ReviewPublicationEvent { ReviewId = 3, UserId = users[1], RecordedAt = new(2026, 2, 3, 0, 0, 0, DateTimeKind.Utc) });
        await db.SaveChangesAsync();

        const string dates = "?from=2026-02-01&to=2026-02-03";
        using var denied = await free.GetAsync(Route + dates + $"&userId={users[0]}");
        using var unauthorized = await guest.GetAsync(Route + dates);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        using var response = await owner.GetAsync(Route + dates + $"&userId={users[1]}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var report = (await response.Content.ReadFromJsonAsync<ActivityComparisonDto>())!;
        Assert.Equal(expires.UtcDateTime, report.AccessEndsAt);
        Assert.Equal(clock.UtcNow.UtcDateTime, report.CheckedAt);
        Assert.Equal(new ActivityComparisonPeriod(new(2026, 2, 1), new(2026, 2, 3), 2, 0, 2, 1, 1), report.Current);
        Assert.Equal(new ActivityComparisonPeriod(new(2026, 1, 29), new(2026, 1, 31), 2, 2, 2, 1, 1), report.Previous);
        foreach (var slice in new[] { report.Current, report.Previous })
        {
            var basic = (await owner.GetFromJsonAsync<ActivityReportDto>(
                $"/api/reports/me/activity?from={slice.From:yyyy-MM-dd}&to={slice.To:yyyy-MM-dd}"))!;
            Assert.Equal(basic.ActiveDays, slice.ActiveDays);
            Assert.Equal(basic.EndingStreak, slice.EndingStreak);
            Assert.Equal(basic.LongestStreak, slice.LongestStreak);
            Assert.Equal(basic.Months.Sum(month => month.LibraryChanges), slice.LibraryChanges);
            Assert.Equal(basic.Months.Sum(month => month.ReviewsPublished), slice.ReviewsPublished);
        }
        foreach (var invalid in new[] { "?from=1970-01-01&to=1970-01-01", "?from=2024-01-01&to=2026-02-01" })
        {
            using var badRange = await owner.GetAsync(Route + invalid);
            Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);
        }
        await db.PlanBenefits.Where(benefit => benefit.PlanId == 2 && benefit.Key == PlanBenefit.ActivityComparison)
            .ExecuteUpdateAsync(update => update.SetProperty(benefit => benefit.Value, 0));
        using var disabled = await owner.GetAsync(Route + dates);
        Assert.Equal(HttpStatusCode.Forbidden, disabled.StatusCode);
        await db.PlanBenefits.Where(benefit => benefit.PlanId == 2 && benefit.Key == PlanBenefit.ActivityComparison)
            .ExecuteUpdateAsync(update => update.SetProperty(benefit => benefit.Value, 1));
        clock.UtcNow = expires;
        using var expired = await owner.GetAsync(Route + dates);
        Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
        Assert.Equal("activity_comparison_unavailable", (await expired.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString());
        using var freeBasic = await free.GetAsync("/api/reports/me/activity" + dates);
        using var expiredBasic = await owner.GetAsync("/api/reports/me/activity" + dates);
        Assert.Equal(HttpStatusCode.OK, freeBasic.StatusCode);
        Assert.Equal(HttpStatusCode.OK, expiredBasic.StatusCode);

        LibraryEvent Change(int ownerId, DateOnly day, LibraryEventType type) => new()
        {
            UserId = ownerId, GameId = game.Id, Type = type, OccurredOn = day,
            RecordedAt = clock.UtcNow.UtcDateTime, ToStatus = LibraryStatus.Playing,
        };
    }
}

public sealed class ActivityComparisonMySqlFactAttribute : FactAttribute
{
    public ActivityComparisonMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ActivityComparisonTests.MySqlConnection)))
            Skip = "Requires a dedicated local MySQL activity comparison schema.";
    }
}
