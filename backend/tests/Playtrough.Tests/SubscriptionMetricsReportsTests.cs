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

public sealed class SubscriptionMetricsReportsTests
{
    internal const string MySqlConnection = "PLAYTROUGHT_SUB_METRICS_TEST_MYSQL";
    private const string Route = "/api/admin/reports/subscriptions";

    [Fact]
    public Task ReportsHistoricalAccessAndCashMovementsForAdmins()
        => VerifyAsync(clock => new GamesApiTestContext(clock: clock));

    [SubscriptionMetricsMySqlFact]
    public async Task MySqlReconcilesDatesAndDecimalTotals()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_sub_metrics_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL subscription metrics schema.");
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
        var clock = new CatalogPersistenceClock { UtcNow = new(2026, 2, 5, 12, 0, 0, TimeSpan.Zero) };
        using var context = create(clock);
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var user = await context.AuthenticatedClientAsync();
        using var guest = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.Where(item => item.UserName == "games_user_3").Select(item => item.Id).SingleAsync();
        var premium = Enumerable.Range(0, 7).Select(_ => new UserSubscription
            { UserId = owner, PlanId = 2, Status = UserSubscriptionStatus.Expired }).ToArray();
        var free = new UserSubscription { UserId = owner, PlanId = 1 };
        db.AddRange(premium);
        db.Add(free);
        await db.SaveChangesAsync();

        var jan = Date(1, 1);
        var feb = Date(2, 1);
        var dec = jan.AddMonths(-1);
        db.AddRange(
            State(premium[0], "activation", UserSubscriptionStatus.Active, jan, Date(2, 5)),
            State(premium[0], "cancellation", UserSubscriptionStatus.Canceled, Date(1, 15), Date(2, 5)),
            State(premium[1], "activation", UserSubscriptionStatus.Active, dec, Date(1, 20)),
            State(premium[1], "payment_failure", UserSubscriptionStatus.PastDue, Date(1, 19), Date(1, 20), Date(1, 23)),
            State(premium[1], "paid_period", UserSubscriptionStatus.Active, Date(1, 22), Date(2, 22)),
            State(premium[2], "activation", UserSubscriptionStatus.Active, Date(1, 4), Date(1, 11)),
            State(premium[2], "expiration", UserSubscriptionStatus.Expired, Date(2, 2), Date(1, 11)),
            State(premium[3], "activation", UserSubscriptionStatus.Active, dec, jan),
            State(premium[4], "activation", UserSubscriptionStatus.Active, Date(1, 5), Date(1, 31)),
            State(premium[4], "payment_reversal", UserSubscriptionStatus.Expired, Date(1, 10), null),
            State(premium[5], "payment_failure", UserSubscriptionStatus.PastDue, Date(1, 31), null),
            State(premium[6], "activation", UserSubscriptionStatus.Active, dec, Date(1, 31)),
            State(premium[6], "payment_failure", UserSubscriptionStatus.PastDue, Date(1, 30), Date(1, 31), Date(2, 2)),
            State(free, "activation", UserSubscriptionStatus.Active, Date(1, 30), Date(2, 28)));
        var ongoing = Payment(premium[0], "1", "approved", "ARS", 8500m, jan);
        var laterRefund = Payment(premium[2], "2", "refunded", "ARS", 8500.25m, Date(1, 4));
        var reversed = Payment(premium[4], "3", "charged_back", "ARS", 8500m, Date(1, 5));
        var foreign = Payment(premium[1], "4", "approved", "USD", 12.34m, dec);
        db.AddRange(ongoing, laterRefund, reversed, foreign,
            Payment(premium[5], "5", "rejected", "ARS", 8500m, jan),
            Payment(free, "6", "approved", "ARS", 100m, jan));
        db.AddRange(Refund(ongoing, Date(1, 24), 250.25m),
            Refund(laterRefund, feb, 8500.25m), Refund(reversed, Date(1, 10), 8500m), Refund(foreign, Date(1, 20), 2m));
        await db.SaveChangesAsync();

        using var unauthenticated = await guest.GetAsync(Route);
        using var deniedUser = await user.GetAsync(Route);
        using var deniedModerator = await moderator.GetAsync(Route);
        using var invalid = await admin.GetAsync(Route + "?from=2024-01-01&to=2026-01-31");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedUser.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedModerator.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var response = await admin.GetAsync(Route + "?from=2026-01-01&to=2026-01-31");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var january = (await response.Content.ReadFromJsonAsync<SubscriptionMetricsReportDto>())!;
        Assert.Equal(3, january.ActiveSubscriptions);
        Assert.Equal(3, january.Activations);
        Assert.Equal(3, january.AccessLosses);
        Assert.Equal(feb.AddTicks(-10), january.AsOf);
        Assert.Equal(new SubscriptionCurrencyTotals[] { new("ARS", 25500.25m, 8750.25m, 16750m), new("USD", 0m, 2m, -2m) }, january.ByCurrency);

        var february = (await admin.GetFromJsonAsync<SubscriptionMetricsReportDto>(Route + "?from=2026-02-01&to=2026-02-02"))!;
        Assert.Equal(2, february.ActiveSubscriptions);
        Assert.Equal(0, february.Activations);
        Assert.Equal(1, february.AccessLosses);
        Assert.Equal(new SubscriptionCurrencyTotals("ARS", 0m, 8500.25m, -8500.25m), Assert.Single(february.ByCurrency));

        var beforeGraceEnd = (await admin.GetFromJsonAsync<SubscriptionMetricsReportDto>(Route + "?from=2026-01-20&to=2026-01-20"))!;
        Assert.Equal(3, beforeGraceEnd.ActiveSubscriptions);
        Assert.Equal(0, beforeGraceEnd.AccessLosses);
        Assert.Single(beforeGraceEnd.ByCurrency);
        var today = (await admin.GetFromJsonAsync<SubscriptionMetricsReportDto>(Route + "?from=2026-02-05&to=2026-02-05"))!;
        Assert.Equal(clock.UtcNow.UtcDateTime, today.AsOf);
        Assert.Equal(1, today.ActiveSubscriptions);
        Assert.Equal(1, today.AccessLosses);

        static DateTime Date(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);
        static SubscriptionStateHistory State(UserSubscription subscription, string reason, UserSubscriptionStatus status,
            DateTime at, DateTime? paidThrough, DateTime? grace = null)
            => new() { SubscriptionId = subscription.Id, Reason = reason, Status = status,
                RecordedAt = at, PaidThrough = paidThrough, GraceUntil = grace };
        static PaymentRecord Payment(UserSubscription subscription, string id, string status, string currency, decimal amount, DateTime at)
            => new() { SubscriptionId = subscription.Id, Provider = "fixture", ExternalPaymentId = id, ExternalInvoiceId = id,
                Status = status, Currency = currency, Amount = amount, ApprovedAt = at, PeriodStart = at, PeriodEnd = at.AddMonths(1) };
        static SubscriptionPaymentRefund Refund(PaymentRecord payment, DateTime at, decimal amount)
            => new() { Payment = payment, RecordedAt = at, Amount = amount };
    }
}

public sealed class SubscriptionMetricsMySqlFactAttribute : FactAttribute
{
    public SubscriptionMetricsMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SubscriptionMetricsReportsTests.MySqlConnection)))
            Skip = "Requires a dedicated local MySQL subscription metrics schema.";
    }
}
