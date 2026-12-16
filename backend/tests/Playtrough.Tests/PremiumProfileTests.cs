using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Users;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class PremiumProfileTests
{
    private const string Mine = "/api/users/me";
    private const string PublicProfile = "/api/users/games_user_1";

    [Fact]
    public async Task ThemeIsVisibleToTheOwnerAndAllowedViewersOnlyWhilePremiumIsEffective()
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        using var context = new GamesApiTestContext(clock: clock);
        using var owner = await context.AuthenticatedClientAsync();
        using var viewer = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userIds = await db.Users.OrderBy(user => user.Id).Select(user => user.Id).ToArrayAsync();
        var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == SubscriptionPlanCode.Premium);
        var subscription = new UserSubscription
        {
            UserId = userIds[0], PlanId = plan.Id, Status = UserSubscriptionStatus.Active,
            PaidThrough = clock.UtcNow.UtcDateTime.AddDays(1),
        };
        db.UserSubscriptions.Add(subscription);
        await db.SaveChangesAsync();

        Assert.Equal("classic", (await owner.GetFromJsonAsync<MyProfileDto>(Mine))!.PremiumTheme);
        using var save = await owner.PutAsJsonAsync(Mine, new { premiumTheme = "solar", bio = "Me gusta jugar en equipo." });
        save.EnsureSuccessStatusCode();
        var profile = (await save.Content.ReadFromJsonAsync<MyProfileDto>())!;
        Assert.Equal("solar", profile.PremiumTheme);
        Assert.Equal("Me gusta jugar en equipo.", profile.Bio);
        Assert.Equal("solar", (await viewer.GetFromJsonAsync<ProfileDto>(PublicProfile))!.PremiumTheme);

        using var privacy = await owner.PutAsJsonAsync(Mine + "/privacy", new { visibility = "private" });
        privacy.EnsureSuccessStatusCode();
        using var restricted = (await viewer.GetFromJsonAsync<JsonDocument>(PublicProfile))!;
        Assert.True(restricted.RootElement.GetProperty("isRestricted").GetBoolean());
        Assert.False(restricted.RootElement.TryGetProperty("premiumTheme", out _));
        Assert.Equal("solar", (await owner.GetFromJsonAsync<MyProfileDto>(Mine))!.PremiumTheme);

        db.Friendships.Add(new Friendship { UserLowId = userIds[0], UserHighId = userIds[1], CreatedAt = clock.UtcNow.UtcDateTime });
        await db.SaveChangesAsync();
        Assert.Equal("solar", (await viewer.GetFromJsonAsync<ProfileDto>(PublicProfile))!.PremiumTheme);

        clock.UtcNow = clock.UtcNow.AddDays(1);
        Assert.Null((await owner.GetFromJsonAsync<MyProfileDto>(Mine))!.PremiumTheme);
        Assert.Null((await viewer.GetFromJsonAsync<ProfileDto>(PublicProfile))!.PremiumTheme);
        Assert.Equal("solar", await db.Users.Where(user => user.Id == userIds[0]).Select(user => user.PremiumTheme).SingleAsync());
    }

    [Theory]
    [InlineData("glacial", HttpStatusCode.Forbidden, "premium_required")]
    [InlineData("custom", HttpStatusCode.BadRequest, "invalid_premium_theme")]
    public async Task RejectedThemeLeavesOtherProfileFieldsUntouched(string theme, HttpStatusCode status, string code)
    {
        using var context = new GamesApiTestContext();
        using var owner = await context.AuthenticatedClientAsync();
        using var response = await owner.PutAsJsonAsync(Mine, new { premiumTheme = theme, bio = "No debe guardarse" });
        Assert.Equal(status, response.StatusCode);
        using var problem = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        Assert.Null((await owner.GetFromJsonAsync<MyProfileDto>(Mine))!.Bio);
    }
}
