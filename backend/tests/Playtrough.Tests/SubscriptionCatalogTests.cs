using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class SubscriptionCatalogTests
{
    [Fact]
    public async Task AnonymousCatalogShowsServerTermsAndMarksFutureBenefitsUnavailable()
    {
        using var context = new GamesApiTestContext();
        using var anonymous = context.Factory.CreateClient();

        var plans = await Plans(anonymous);

        Assert.Collection(plans,
            free =>
            {
                Assert.Equal(("free", 1, 0m, "ARS", (string?)null),
                    (free.Code, free.Version, free.Price, free.Currency, free.Interval));
                Assert.Equal(new PlanBenefitDto(PlanBenefit.RecommendationsPerDay, 5, false), Assert.Single(free.Benefits));
            },
            premium =>
            {
                Assert.Equal("premium", premium.Code);
                Assert.Equal(1, premium.Version);
                Assert.Null(premium.Price);
                Assert.Equal("ARS", premium.Currency);
                Assert.Equal("month", premium.Interval);
                Assert.Equal(new PlanBenefitDto(PlanBenefit.RecommendationsUnlimited, 1, false),
                    Assert.Single(premium.Benefits, benefit => benefit.Key == PlanBenefit.RecommendationsUnlimited));
                Assert.Contains(new PlanBenefitDto(PlanBenefit.ActivityComparison, 1, true), premium.Benefits);
                Assert.Contains(new PlanBenefitDto(PlanBenefit.PremiumAppearance, 1, true), premium.Benefits);
            });
    }

    [Fact]
    public async Task PublishedVersionPreservesHistoryAndWithdrawalHasNoFallbackToTheOldOffer()
    {
        using var context = new GamesApiTestContext();
        using var user = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var revised = new SubscriptionPlan
        {
            Code = SubscriptionPlanCode.Premium, Version = 2, Price = 1200.50m,
            Currency = "ARS", Interval = SubscriptionInterval.Month, IsActive = true,
            Benefits = { new PlanBenefit { Key = PlanBenefit.RecommendationsPerDay, Value = 20 } },
        };
        db.SubscriptionPlans.Add(revised);
        await db.SaveChangesAsync();

        var plan = Assert.Single(await Plans(user), item => item.Code == "premium");
        Assert.Equal(2, plan.Version);
        Assert.Equal(1200.50m, plan.Price);
        Assert.Collection(plan.Benefits,
            benefit => Assert.Equal(new PlanBenefitDto(PlanBenefit.PremiumAppearance, 1, true), benefit),
            benefit => Assert.Equal(new PlanBenefitDto(PlanBenefit.RecommendationsUnlimited, 1, false), benefit));
        var original = await db.SubscriptionPlans.AsNoTracking().Include(item => item.Benefits)
            .SingleAsync(item => item.Code == SubscriptionPlanCode.Premium && item.Version == 1);
        Assert.Null(original.Price);
        Assert.Equal(15, Assert.Single(original.Benefits, benefit => benefit.Key == PlanBenefit.RecommendationsPerDay).Value);

        using var moderation = await user.GetAsync("/api/moderation/cases");
        Assert.Equal(HttpStatusCode.Forbidden, moderation.StatusCode);
        Assert.False(await db.Roles.AnyAsync(role => role.NormalizedName == "PREMIUM"));

        db.SubscriptionPlans.Add(new SubscriptionPlan
        {
            Code = SubscriptionPlanCode.Premium, Version = 3, Price = revised.Price,
            Currency = revised.Currency, Interval = revised.Interval, IsActive = false,
        });
        await db.SaveChangesAsync();

        Assert.Equal("free", Assert.Single(await Plans(user)).Code);
    }

    [Fact]
    public async Task CatalogStorageRejectsDuplicateVersionsAndZeroPremiumPrices()
    {
        using var context = new GamesApiTestContext();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var duplicate = new SubscriptionPlan
        {
            Code = SubscriptionPlanCode.Premium, Version = 1, Price = 100m, Currency = "ARS",
            Interval = SubscriptionInterval.Month, IsActive = true,
        };
        db.SubscriptionPlans.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.Entry(duplicate).State = EntityState.Detached;

        db.SubscriptionPlans.Add(new SubscriptionPlan
        {
            Code = SubscriptionPlanCode.Premium, Version = 2, Price = 0m, Currency = "ARS",
            Interval = SubscriptionInterval.Month, IsActive = true,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static async Task<SubscriptionPlanDto[]> Plans(HttpClient client)
        => (await client.GetFromJsonAsync<SubscriptionPlanDto[]>("/api/plans"))!;
}
