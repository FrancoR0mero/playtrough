using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Users;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class PremiumAppearanceTests
{
    private const string Route = "/api/users/me/premium-appearance";

    [Fact]
    public async Task PendingAndExpiredAccessHideThemesAndRenewalRestoresTheSavedChoice()
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        var now = clock.UtcNow.UtcDateTime;
        using var context = new GamesApiTestContext(clock: clock);
        using var guest = context.Factory.CreateClient();
        using var owner = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ownerId = await db.Users.Where(user => user.UserName == "games_user_1").Select(user => user.Id).SingleAsync();
        var planId = await db.SubscriptionPlans.Where(plan => plan.Code == SubscriptionPlanCode.Premium)
            .Select(plan => plan.Id).SingleAsync();

        using var anonymousRead = await guest.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousRead.StatusCode);
        using var anonymousWrite = await guest.PutAsJsonAsync(Route, new { theme = "solar" });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousWrite.StatusCode);
        await AssertUnavailable(owner);

        var subscription = new UserSubscription { UserId = ownerId, PlanId = planId };
        db.UserSubscriptions.Add(subscription);
        await db.SaveChangesAsync();
        await AssertUnavailable(owner);

        subscription.Status = UserSubscriptionStatus.Active;
        await db.SaveChangesAsync();
        await AssertUnavailable(owner);

        var paidThrough = now.AddDays(2);
        subscription.CurrentPeriodStart = now;
        subscription.PaidThrough = paidThrough;
        await db.SaveChangesAsync();
        Assert.Equal(new(true, "classic", paidThrough), await Read(owner));
        Assert.Equal(new(true, "nebula", paidThrough), await Save(owner, "nebula"));
        Assert.Equal(new(true, "nebula", paidThrough), await Read(owner));
        await AssertUnavailable(other);

        subscription.Status = UserSubscriptionStatus.Canceled;
        await db.SaveChangesAsync();
        Assert.Equal(new(true, "nebula", paidThrough), await Read(owner));
        Assert.Equal(new(true, "glacial", paidThrough), await Save(owner, "glacial"));

        clock.UtcNow = new DateTimeOffset(paidThrough, TimeSpan.Zero);
        await AssertUnavailable(owner);
        Assert.Equal("glacial", await db.Users.Where(user => user.Id == ownerId).Select(user => user.PremiumTheme).SingleAsync());

        var renewalEnd = paidThrough.AddMonths(1);
        db.UserSubscriptions.Add(new UserSubscription
        {
            UserId = ownerId, PlanId = planId, Status = UserSubscriptionStatus.Active,
            CurrentPeriodStart = paidThrough, PaidThrough = renewalEnd,
        });
        await db.SaveChangesAsync();
        Assert.Equal(new(true, "glacial", renewalEnd), await Read(owner));
        Assert.Equal(new(true, "classic", renewalEnd), await Save(owner, "classic"));
        Assert.Null(await db.Users.Where(user => user.Id == ownerId).Select(user => user.PremiumTheme).SingleAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("custom")]
    [InlineData("solar\n")]
    public async Task OnlyThePredefinedThemesAreAccepted(string? theme)
    {
        using var context = new GamesApiTestContext();
        using var owner = await context.AuthenticatedClientAsync();
        using var response = await owner.PutAsJsonAsync(Route, new { theme });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task AssertUnavailable(HttpClient user)
    {
        Assert.Equal(new(false, null, null), await Read(user));
        using var result = await user.PutAsJsonAsync(Route, new { theme = "solar" });
        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
    }

    private static async Task<PremiumAppearanceDto> Read(HttpClient user)
        => (await user.GetFromJsonAsync<PremiumAppearanceDto>(Route))!;

    private static async Task<PremiumAppearanceDto> Save(HttpClient user, string theme)
    {
        using var result = await user.PutAsJsonAsync(Route, new { theme });
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadFromJsonAsync<PremiumAppearanceDto>())!;
    }
}
