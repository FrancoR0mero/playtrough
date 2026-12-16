using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Dtos.Reviews;
using Playtrough.Api.Dtos.Timeline;
using Playtrough.Api.Events;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class PremiumSocialAppearanceTests
{
    [Fact]
    public Task SocialContentShowsTheCurrentAuthorThemeWithoutChangingPreviouslyPublishedContent()
        => VerifySocialAppearanceAsync(null);

    [SubscriptionConfirmationMySqlFact]
    public async Task MySqlSocialContentUsesTheSamePremiumThemeRules()
    {
        var connection = await SubscriptionConfirmationTests.PrepareMySqlAsync("_social_appearance");
        await VerifySocialAppearanceAsync(services => SubscriptionConfirmationTests.ConfigureMySql(services, connection));
    }

    private static async Task VerifySocialAppearanceAsync(Action<IServiceCollection>? configure)
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        using var context = new GamesApiTestContext(concurrent: true, clock: clock, configure: configure, runOutboxWorker: false);
        using var author = await context.AuthenticatedClientAsync();
        using var viewer = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await db.Users.OrderBy(user => user.Id).Select(user => user.Id).ToArrayAsync();
        var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == SubscriptionPlanCode.Premium);
        db.UserSubscriptions.Add(new UserSubscription
        {
            UserId = ids[0], PlanId = plan.Id, Status = UserSubscriptionStatus.Canceled,
            PaidThrough = clock.UtcNow.UtcDateTime.AddDays(1),
        });
        db.Friendships.Add(new Friendship { UserLowId = ids[0], UserHighId = ids[1], CreatedAt = clock.UtcNow.UtcDateTime });
        await db.SaveChangesAsync();
        await SaveTheme("nebula");

        var game = await ReviewEndpointsTests.OpenGameAsync(author);
        using var review = await author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me", new { rating = 4.5m, text = "Una buena partida" });
        review.EnsureSuccessStatusCode();
        using var group = await author.PostAsJsonAsync("/api/groups", new
        {
            name = "Aventuras", description = "Reseñas y partidas", genreId = "rpg",
            subgenreIds = new[] { "jrpg" }, privacy = "public",
        });
        group.EnsureSuccessStatusCode();
        var groupId = (await group.Content.ReadFromJsonAsync<GroupDto>())!.Id;
        using var joined = await viewer.PutAsync($"/api/groups/{groupId}/membership", null);
        joined.EnsureSuccessStatusCode();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        using var sender = await ChatLiveTests.Socket.OpenAsync(context, author, deadline.Token);
        using var receiver = await ChatLiveTests.Socket.OpenAsync(context, viewer, deadline.Token);
        await sender.JoinAsync(groupId);
        await receiver.JoinAsync(groupId);
        var clientId = Guid.NewGuid();
        var sent = (await sender.InvokeAsync("SendMessage", groupId, clientId, "Hola equipo")).GetProperty("result");
        Assert.Equal("nebula", sent.GetProperty("premiumTheme").GetString());
        var id = sent.GetProperty("id").GetString();
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(deadline.Token);
        var delivered = (await receiver.EventAsync("MessageCreated"))[0];
        Assert.Equal(id, delivered.GetProperty("id").GetString());
        Assert.Equal("nebula", delivered.GetProperty("premiumTheme").GetString());
        await AssertSurfaces("nebula");

        await SaveTheme("solar");
        await AssertSurfaces("solar");
        var replay = (await sender.InvokeAsync("SendMessage", groupId, clientId, "Hola equipo")).GetProperty("result");
        Assert.Equal(id, replay.GetProperty("id").GetString());
        Assert.Equal("solar", replay.GetProperty("premiumTheme").GetString());

        clock.UtcNow = clock.UtcNow.AddDays(1);
        await AssertSurfaces(null);

        async Task SaveTheme(string theme)
        {
            using var response = await author.PutAsJsonAsync("/api/users/me/premium-appearance", new { theme });
            response.EnsureSuccessStatusCode();
        }

        async Task AssertSurfaces(string? theme)
        {
            var entry = Assert.Single((await viewer.GetFromJsonAsync<FeedPageDto>("/api/feed"))!.Items);
            Assert.Equal(theme, entry.PremiumTheme);
            Assert.Equal(theme, (await viewer.GetFromJsonAsync<FeedEntryDto>($"/api/timeline/entries/{entry.Id}"))!.PremiumTheme);
            var timeline = (await viewer.GetFromJsonAsync<TimelinePageDto>("/api/users/games_user_1/timeline"))!;
            Assert.Equal(theme, Assert.Single(timeline.Items).PremiumTheme);
            var reviews = (await viewer.GetFromJsonAsync<ReviewListResponse>($"/api/games/{game.Id}/reviews"))!;
            Assert.Equal(theme, Assert.Single(reviews.Items).Author.PremiumTheme);
            var groupReviews = (await viewer.GetFromJsonAsync<GroupReviewPageDto>($"/api/groups/{groupId}/reviews"))!;
            Assert.Equal(theme, Assert.Single(groupReviews.Items).PremiumTheme);
            var history = (await viewer.GetFromJsonAsync<ChatHistoryPageDto>($"/api/groups/{groupId}/messages"))!;
            var message = Assert.Single(history.Items);
            Assert.Equal(id, message.Id);
            Assert.Equal(theme, message.PremiumTheme);
            var states = (await viewer.GetFromJsonAsync<ChatMessageStateDto[]>($"/api/groups/{groupId}/messages/state?ids={id}"))!;
            Assert.Equal(theme, Assert.Single(states).PremiumTheme);
        }
    }
}
