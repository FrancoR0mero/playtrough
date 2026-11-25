using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class AccountSubscriptionsTests
{
    private const string Route = "/api/subscriptions/me";

    [Fact]
    public async Task GuestsAreChallengedAndAUserOnlySeesTheirOwnPlan()
    {
        using var context = new GamesApiTestContext();
        using var guest = context.Factory.CreateClient();
        using var owner = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ownerId = await OwnerId(db);
        var historical = new SubscriptionPlan
        {
            Code = SubscriptionPlanCode.Premium, Version = 2, Price = 8500m, Currency = "ARS",
            Interval = SubscriptionInterval.Month, IsActive = false,
        };
        db.UserSubscriptions.Add(new UserSubscription
        {
            UserId = ownerId, Plan = historical, Status = UserSubscriptionStatus.Active, PaidThrough = DateTime.UtcNow.AddDays(2),
        });
        await db.SaveChangesAsync();

        using var unauthorized = await guest.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        var owns = (await owner.GetFromJsonAsync<AccountSubscriptionDto>(Route))!;
        Assert.Equal("premium", owns.EffectivePlan);
        Assert.Equal(8500m, owns.Plan!.Price);
        Assert.Equal(2, owns.Plan.Version);

        var empty = await other.GetFromJsonAsync<AccountSubscriptionDto>($"{Route}?userId={ownerId}");
        Assert.Equal(new AccountSubscriptionDto("none", "free", null, null, null), empty);
    }

    [Theory]
    [InlineData(UserSubscriptionStatus.Pending, null, null, "pending", "free", null, false)]
    [InlineData(UserSubscriptionStatus.Active, null, null, "pending", "free", null, false)]
    [InlineData(UserSubscriptionStatus.Active, 3, null, "active", "premium", 3, true)]
    [InlineData(UserSubscriptionStatus.Active, 0, null, "expired", "free", 0, false)]
    [InlineData(UserSubscriptionStatus.PastDue, null, 2, "pastDue", "free", null, false)]
    [InlineData(UserSubscriptionStatus.PastDue, -1, 2, "pastDue", "premium", 2, false)]
    [InlineData(UserSubscriptionStatus.Canceled, 2, 5, "canceled", "premium", 2, false)]
    [InlineData(UserSubscriptionStatus.Expired, -2, -1, "expired", "free", -1, false)]
    public async Task StatusAndDatesReflectEffectiveAccessWithoutRelyingOnTheStoredStatusAlone(
        UserSubscriptionStatus persisted, int? paidDays, int? graceDays, string expectedStatus,
        string expectedPlan, int? endDays, bool renews)
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        var now = clock.UtcNow.UtcDateTime;
        using var context = new GamesApiTestContext(clock: clock);
        using var user = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var premium = await db.SubscriptionPlans.Select(item => new { item.Id, item.Code })
            .SingleAsync(item => item.Code == SubscriptionPlanCode.Premium);
        db.UserSubscriptions.Add(new UserSubscription
        {
            UserId = await OwnerId(db), PlanId = premium.Id, Status = persisted,
            PaidThrough = paidDays is { } paid ? now.AddDays(paid) : null,
            GraceUntil = graceDays is { } grace ? now.AddDays(grace) : null,
            NextRenewalAt = now.AddDays(3),
        });
        await db.SaveChangesAsync();

        var response = (await user.GetFromJsonAsync<AccountSubscriptionDto>(Route))!;
        Assert.Equal(expectedStatus, response.Status);
        Assert.Equal(expectedPlan, response.EffectivePlan);
        Assert.Equal(endDays is { } end ? now.AddDays(end) : (DateTime?)null, response.AccessEndsAt);
        Assert.Equal(renews ? now.AddDays(3) : (DateTime?)null, response.NextRenewalAt);
    }

    private static Task<int> OwnerId(AppDbContext db)
        => db.Users.Where(item => item.UserName == "games_user_1").Select(item => item.Id).SingleAsync();
}
