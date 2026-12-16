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

public sealed class OutcomeReportsTests
{
    [Fact]
    public Task ReportsRespectScopeAndCountOutcomesWithoutDoubleCounting()
        => VerifyAsync(null);

    [OutcomeReportsMySqlFact]
    public async Task MySqlReturnsTheSameReportAggregates()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(OutcomeReportsMySqlFactAttribute.Variable));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_outcome_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL outcomes schema.");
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
        var clock = new CatalogPersistenceClock { UtcNow = Day(2, 10) };
        using var context = new GamesApiTestContext(clock: clock, configure: configure);
        using var user = await context.AuthenticatedClientAsync();
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var visitor = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync(item => item.UserName == "games_user_1");
        var other = await db.Users.SingleAsync(item => item.UserName == "games_user_2");
        await SeedAsync(db, owner, other);

        const string progressPath = "/api/reports/me/library/progress";
        const string premiumPath = "/api/admin/reports/premium-funnel";
        const string recommendationsPath = "/api/admin/reports/recommendations";
        const string january = "from=2026-01-01&to=2026-01-31";
        using var unauthorized = await visitor.GetAsync($"{progressPath}?{january}");
        using var forbidden = await user.GetAsync($"{premiumPath}?{january}");
        using var forbiddenExport = await user.GetAsync($"{recommendationsPath}/export?format=pdf&{january}");
        using var invalid = await admin.GetAsync($"{recommendationsPath}?from=2026-02-01&to=2026-01-01");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenExport.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var progress = (await user.GetFromJsonAsync<LibraryProgressReportDto>($"{progressPath}?{january}"))!;
        Assert.Equal((5, 1), (progress.AddedGames, progress.BacklogCount));
        Assert.Equal(
            [new("backlog", 1), new("playing", 1), new("beaten", 2), new("abandoned", 1)],
            progress.AddedByStatus);
        Assert.Equal("Juego 3", Assert.Single(progress.OldestBacklog).Game);
        var isolated = (await admin.GetFromJsonAsync<LibraryProgressReportDto>($"{progressPath}?{january}"))!;
        Assert.Equal(1, isolated.AddedGames);
        Assert.Equal("Juego 5", Assert.Single(isolated.OldestBacklog).Game);
        var february = (await user.GetFromJsonAsync<LibraryProgressReportDto>($"{progressPath}?from=2026-02-01&to=2026-02-01"))!;
        Assert.Equal((1, 1), (february.AddedGames, february.BacklogCount));
        Assert.Equal(new LibraryReportStatus("playing", 1), Assert.Single(february.AddedByStatus, item => item.Count > 0));
        var empty = (await user.GetFromJsonAsync<LibraryProgressReportDto>($"{progressPath}?from=2026-02-02&to=2026-02-02"))!;
        Assert.Equal((0, 1), (empty.AddedGames, empty.BacklogCount));

        var funnel = (await admin.GetFromJsonAsync<PremiumFunnelReportDto>($"{premiumPath}?{january}"))!;
        Assert.Equal((3, 2, 2, 1, 1, 2, 1), (funnel.CheckoutsStarted, funnel.CheckoutsReady, funnel.FirstPayments,
            funnel.EligibleForRenewal, funnel.Renewed, funnel.RejectedRenewalPeriods, funnel.RecoveredRenewalPeriods));
        var recommendations = (await admin.GetFromJsonAsync<RecommendationUsefulnessReportDto>($"{recommendationsPath}?{january}"))!;
        Assert.Equal((1, 3, 1, 1, 1), (recommendations.Generations, recommendations.Suggested, recommendations.Helpful,
            recommendations.Unhelpful, recommendations.Unrated));
        Assert.Equal(1, Assert.Single(recommendations.Months).Unrated);
        foreach (var (client, path) in new[] { (user, progressPath), (admin, premiumPath), (admin, recommendationsPath) })
        {
            using var csv = await client.GetAsync($"{path}/export?format=csv&{january}");
            using var pdf = await client.GetAsync($"{path}/export?format=pdf&{january}");
            csv.EnsureSuccessStatusCode();
            pdf.EnsureSuccessStatusCode();
            Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
            if (path == progressPath)
                Assert.Contains("Estado actual de los juegos agregados", await csv.Content.ReadAsStringAsync());
        }
    }

    internal static async Task SeedAsync(AppDbContext db, ApplicationUser owner, ApplicationUser other)
    {
        var games = Enumerable.Range(1, 7).Select(index => new Game
        {
            Provider = "fixture", ExternalId = index, Name = $"Juego {index}", Slug = $"juego-{index}",
        }).ToArray();
        db.Games.AddRange(games);
        await db.SaveChangesAsync();
        db.LibraryEntries.AddRange(
            Entry(owner.Id, games[0], Day(1, 31).AddHours(23), LibraryStatus.Completed),
            Entry(owner.Id, games[1], Day(1, 1), LibraryStatus.Beaten),
            Entry(owner.Id, games[2], Day(1, 2), LibraryStatus.Backlog),
            Entry(owner.Id, games[3], Day(1, 15), LibraryStatus.Playing, Day(2, 5)),
            Entry(owner.Id, games[4], Day(1, 20), LibraryStatus.Abandoned),
            Entry(owner.Id, games[5], Day(2, 1), LibraryStatus.Playing),
            Entry(other.Id, games[4], Day(1, 1), LibraryStatus.Backlog));
        db.LibraryEvents.AddRange(new LibraryEvent
        {
            GameId = games[6].Id, UserId = owner.Id, Type = LibraryEventType.Added, ToStatus = LibraryStatus.Backlog,
            OccurredOn = DateOnly.FromDateTime(Day(1, 4)), RecordedAt = Day(1, 4),
        }, new LibraryEvent
        {
            GameId = games[6].Id, UserId = owner.Id, Type = LibraryEventType.Removed, FromStatus = LibraryStatus.Backlog,
            OccurredOn = DateOnly.FromDateTime(Day(1, 7)), RecordedAt = Day(1, 7),
        });
        var renewed = Subscription(owner.Id, Day(1, 2), SubscriptionOperationStatus.Ready);
        var newCycle = Subscription(owner.Id, Day(1, 30), SubscriptionOperationStatus.Ready);
        Subscription(owner.Id, Day(1, 20), SubscriptionOperationStatus.Rejected);
        Subscription(owner.Id, Day(1, 20), SubscriptionOperationStatus.Ready, planId: 1);
        Subscription(owner.Id, Day(1, 1).AddDays(-1), SubscriptionOperationStatus.Ready);
        await db.SaveChangesAsync();
        db.PaymentRecords.AddRange(
            Payment(renewed, "first", Day(1, 2), Day(1, 2), "approved"),
            Payment(renewed, "first-duplicate", Day(1, 2).AddHours(1), Day(1, 2), "approved"),
            Payment(renewed, "failed", Day(2, 2), Day(2, 2), "rejected"),
            Payment(renewed, "renewed", Day(2, 2).AddHours(1), Day(2, 3), "approved"),
            Payment(renewed, "unknown-date", Day(2, 8), null, "rejected"),
            Payment(newCycle, "new", Day(1, 30), Day(1, 30), "approved"));
        var generation = Generation(owner.Id, Day(1, 15));
        generation.Items.Add(new() { GameId = games[0].Id, Position = 1, Reason = "Razón", IsHelpful = true });
        generation.Items.Add(new() { GameId = games[1].Id, Position = 2, Reason = "Razón", IsHelpful = false });
        generation.Items.Add(new() { GameId = games[2].Id, Position = 3, Reason = "Razón" });
        db.RecommendationGenerations.AddRange(generation, Generation(other.Id, Day(2, 10)));
        await db.SaveChangesAsync();

        UserSubscription Subscription(int userId, DateTime date, SubscriptionOperationStatus status, int planId = 2)
        {
            var item = new UserSubscription { UserId = userId, PlanId = planId };
            db.SubscriptionOperations.Add(new()
            {
                Subscription = item, UserId = item.UserId, CreatedAt = date, Status = status,
                IdempotencyKey = Guid.NewGuid(), PayerEmail = "fixture@example.com",
            });
            return item;
        }
    }

    private static DateTime Day(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static LibraryEntry Entry(int owner, Game game, DateTime added, LibraryStatus status, DateTime? changed = null)
        => new() { GameId = game.Id, UserId = owner, AddedAt = added, Status = status,
            StatusChangedOn = DateOnly.FromDateTime(changed ?? added) };

    private static PaymentRecord Payment(UserSubscription subscription, string id, DateTime cycle, DateTime? updatedAt,
        string status) => new()
    {
        SubscriptionId = subscription.Id, Provider = "fixture", ExternalPaymentId = id, ExternalInvoiceId = id,
        Status = status, Currency = "ARS", Amount = 100m, ApprovedAt = status == "approved" ? updatedAt : null,
        ProviderUpdatedAt = updatedAt, PeriodStart = cycle, PeriodEnd = cycle.AddMonths(1),
    };

    private static RecommendationGeneration Generation(int userId, DateTime created) => new()
    {
        UserId = userId, OperationId = Guid.NewGuid(), ContextHash = "fixture", Provider = "fixture",
        Model = "fixture", PromptVersion = "1", CreatedAt = created, ExpiresAt = created.AddDays(1),
    };
}

public sealed class OutcomeReportsMySqlFactAttribute : FactAttribute
{
    internal const string Variable = "PLAYTROUGHT_OUTCOME_REPORTS_TEST_MYSQL";

    public OutcomeReportsMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = "Requires a dedicated local MySQL outcomes schema.";
    }
}
