using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Playtrough.Api.Moderation;
using Xunit;

namespace Playtrough.Tests;

public sealed class TextModerationAdminTests
{
    private const string Policy = "/api/admin/moderation/policy";

    [Fact]
    public async Task OnlyAdminCanPublishAndInvalidSettingsLeaveHistoryUnchanged()
    {
        using var context = new GamesApiTestContext();
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        var toggle = Change(1, false);
        using var deniedGet = await moderator.GetAsync(Policy);
        using var deniedPut = await moderator.PutAsJsonAsync(Policy, toggle);
        using var deniedHistory = await moderator.GetAsync(Policy + "/history");
        Assert.Equal(HttpStatusCode.Forbidden, deniedGet.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedPut.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedHistory.StatusCode);
        var current = await Read(admin);
        Assert.False(current.DeploymentEnabled);
        Assert.True(current.Current.AnalysisEnabled);

        var invalid = new[]
        {
            toggle with { Thresholds = [new("harassment", -0.01m, null)] },
            toggle with { Thresholds = [new("harassment", 0.6m, 0.4m)] },
            toggle with { Thresholds = [new("harassment", null, 1.01m)] },
            toggle with { Thresholds = [new("harassment", null, null)] },
            toggle with { Thresholds = [new("harassment", 0m, 1m), new("harassment", 1m, null)] },
            toggle with { Thresholds = [new("Harassment", 0.5m, null)] },
            toggle with { Thresholds = [null] },
            toggle with { AutomaticHideEnabled = true },
            toggle with { AnalysisEnabled = null },
        };
        foreach (var candidate in invalid)
        {
            using var response = await admin.PutAsJsonAsync(Policy, candidate);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        var history = (await admin.GetFromJsonAsync<ModerationPage<ModerationPolicySnapshot>>(Policy + "/history"))!;
        Assert.Equal(1, Assert.Single(history.Items).Id);
    }

    [Fact]
    public async Task ConcurrentPublicationHasOneWinnerAndPreservesBothVersions()
    {
        using var context = new GamesApiTestContext(concurrent: true);
        using var first = await context.AuthenticatedClientAsync("Admin");
        using var second = await context.AuthenticatedClientAsync("Admin");
        var candidate = Change(1, false) with { Thresholds = [new("harassment", 0m, 1m)] };
        var responses = await Task.WhenAll(first.PutAsJsonAsync(Policy, candidate), second.PutAsJsonAsync(Policy, candidate));
        using var winner = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        using var loser = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        var published = (await winner.Content.ReadFromJsonAsync<ModerationPolicySettings>())!.Current;
        Assert.Equal(1, published.PreviousVersionId);
        Assert.NotNull(published.CreatedById);
        Assert.NotNull(published.CreatedAt);
        Assert.False(published.AnalysisEnabled);
        Assert.Equal(new ModerationThreshold("harassment", 0m, 1m), Assert.Single(published.Thresholds));
        using var stale = await first.PutAsJsonAsync(Policy, candidate);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var history = (await first.GetFromJsonAsync<ModerationPage<ModerationPolicySnapshot>>(Policy + "/history"))!;
        Assert.Equal(new[] { published.Id, 1 }, history.Items.Select(item => item.Id));
        Assert.True(history.Items[1].AnalysisEnabled);
        Assert.Null(history.Items[1].CreatedById);
        Assert.Empty(history.Items[1].Thresholds);
    }

    [Fact]
    public async Task PausingRetainsPendingJobsAndResumingUsesTheirOriginalPolicy()
    {
        var provider = new SimulatedTextModerationProvider();
        using var context = new GamesApiTestContext(concurrent: true, configure: services => TextModerationPipelineTests.RegisterProvider(services, provider));
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var games = Enumerable.Range(40, 3).Select(id => GamePersistenceTestContext.LocalGame(DateTime.UtcNow, id)).ToArray();
        db.Games.AddRange(games);
        await db.SaveChangesAsync();

        await PublishReview(games[0]);
        var paused = await Publish(admin, Change(1, false));
        Assert.False(paused.AnalysisEnabled);
        await PublishReview(games[1]);
        var processor = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>();
        await processor.ProcessBatchAsync(default);
        Assert.Empty(provider.Calls);
        Assert.Equal(ModerationAnalysisStatus.Pending, await db.ModerationAnalyses.Select(item => item.Status).SingleAsync());

        var resumed = await Publish(admin, Change(paused.Id, true) with { FlaggedForReview = false });
        await PublishReview(games[2]);
        await processor.ProcessBatchAsync(default);
        var jobs = await db.ModerationAnalyses.AsNoTracking().OrderBy(item => item.Id).ToArrayAsync();
        Assert.Equal(new[] { 1, resumed.Id }, jobs.Select(item => item.PolicyVersionId));
        Assert.Equal(new ModerationRecommendation?[] { ModerationRecommendation.Review, ModerationRecommendation.Allow },
            jobs.Select(item => item.Recommendation));
        Assert.Equal(2, provider.Calls.Count);

        async Task PublishReview(Game game)
        {
            using var response = await author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me", new { rating = 4m, text = "Reseña de prueba." });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
    }

    private static UpdateModerationPolicy Change(int version, bool enabled) => new(version, enabled, true, false, []);

    private static async Task<ModerationPolicySnapshot> Publish(HttpClient admin, UpdateModerationPolicy candidate)
    {
        using var response = await admin.PutAsJsonAsync(Policy, candidate);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ModerationPolicySettings>())!.Current;
    }

    private static async Task<ModerationPolicySettings> Read(HttpClient admin) =>
        (await admin.GetFromJsonAsync<ModerationPolicySettings>(Policy))!;
}
