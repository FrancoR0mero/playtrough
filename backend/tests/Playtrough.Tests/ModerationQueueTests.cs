using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class ModerationQueueTests
{
    private const string Queue = "/api/moderation/cases";

    [Fact]
    public async Task ReportsGroupByVersionAndQueueOrdersAndFiltersCases()
    {
        using var context = new GamesApiTestContext(concurrent: true);
        using var author = await context.AuthenticatedClientAsync();
        using var first = await context.AuthenticatedClientAsync();
        using var second = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = GamePersistenceTestContext.LocalGame(DateTime.UtcNow);
        db.Add(game);
        await db.SaveChangesAsync();
        var reviews = $"/api/games/{game.Id}/reviews/me";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(reviews, new { rating = 4m, text = "Initial review" }));
        var reviewId = await db.Reviews.Select(item => item.Id).SingleAsync();
        var target = reviewId.ToString(CultureInfo.InvariantCulture);

        var sent = await Task.WhenAll(Report(first, "review", target, "spam"), Report(second, "review", target, "hate"));
        Assert.NotEqual(sent[0], sent[1]);
        Assert.Equal(sent[0], await Report(first, "review", target, "other"));
        Assert.Single(await db.ModerationCases.ToArrayAsync());
        Assert.Equal(2, await db.ContentReports.CountAsync());

        await Expect(HttpStatusCode.OK, author.PutAsJsonAsync(reviews, new { rating = 4.5m, text = "Updated review" }));
        await Report(first, "review", target, "other");
        await Report(first, "profile", "games_user_1", "spam");

        var top = await Page(moderator, "?pageSize=1");
        var high = Assert.Single(top.Items);
        Assert.True(top.HasMore);
        Assert.Equal("high", high.Priority);
        Assert.Equal("human", high.Source);
        Assert.Equal(2, high.ReportCount);
        var remaining = await Page(moderator, "?pageSize=1&page=2");
        Assert.NotEqual(high.Id, Assert.Single(remaining.Items).Id);
        Assert.True(remaining.HasMore);
        var lowReviews = await Page(moderator, "?status=open&priority=normal&contentType=review");
        var normal = Assert.Single(lowReviews.Items);
        Assert.False(lowReviews.HasMore);
        Assert.NotEqual(high.ContentVersion, normal.ContentVersion);
        Assert.Equal(high.ContentId, normal.ContentId);
        Assert.Empty((await Page(moderator, "?status=resolved")).Items);
        await Expect(HttpStatusCode.BadRequest, moderator.GetAsync(Queue + "?pageSize=51"));
        await Expect(HttpStatusCode.BadRequest, moderator.GetAsync(Queue + "?priority=urgent"));
        await Expect(HttpStatusCode.BadRequest, moderator.GetAsync(Queue + "?status=99"));

        var firstPage = (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{high.Id}?pageSize=1"))!;
        Assert.Equal("Initial review", firstPage.Evidence!.Text);
        Assert.True(firstPage.Reports.HasMore);
        var lastPage = (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{high.Id}?pageSize=1&page=2"))!;
        Assert.False(lastPage.Reports.HasMore);
        Assert.Equal(new[] { User(first), User(second) }.Order(),
            firstPage.Reports.Items.Concat(lastPage.Reports.Items).Select(item => item.ReporterId).Order());
    }

    [Fact]
    public async Task ClaimHasOneWinnerAndRejectsStaleOrEmptyTokens()
    {
        using var context = new GamesApiTestContext(concurrent: true);
        using var owner = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        await Report(reporter, "profile", "games_user_1", "spam");
        var open = Assert.Single((await Page(moderator)).Items);
        var endpoint = $"{Queue}/{open.Id}/claim";
        await Expect(HttpStatusCode.Conflict, moderator.PostAsJsonAsync(endpoint, new { concurrencyToken = Guid.NewGuid() }));
        await Expect(HttpStatusCode.BadRequest, moderator.PostAsJsonAsync(endpoint, new { concurrencyToken = Guid.Empty }));
        await Expect(HttpStatusCode.Forbidden, owner.PostAsJsonAsync(endpoint, new { concurrencyToken = open.ConcurrencyToken }));
        var request = new ClaimModerationCaseRequest(open.ConcurrencyToken);
        var claims = await Task.WhenAll(moderator.PostAsJsonAsync(endpoint, request), admin.PostAsJsonAsync(endpoint, request));
        using var success = Assert.Single(claims, result => result.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(claims, result => result.StatusCode == HttpStatusCode.Conflict);
        var claimed = (await success.Content.ReadFromJsonAsync<ModerationCaseClaim>())!;
        Assert.Equal("inReview", claimed.Status);
        Assert.NotEqual(open.ConcurrencyToken, claimed.ConcurrencyToken);
        Assert.Contains(claimed.AssignedModeratorId, new[] { User(moderator), User(admin) });
        var inReview = Assert.Single((await Page(admin, "?status=inReview")).Items);
        Assert.Equal(claimed.AssignedModeratorId, inReview.AssignedModeratorId);
        Assert.Equal(claimed.ConcurrencyToken, inReview.ConcurrencyToken);
        Assert.Empty((await Page(admin, "?status=open")).Items);
        await Expect(HttpStatusCode.Conflict, admin.PostAsJsonAsync(endpoint, new { concurrencyToken = claimed.ConcurrencyToken }));
        await Expect(HttpStatusCode.NotFound, admin.PostAsJsonAsync(Queue + "/999999/claim", request));
    }

    [Fact]
    public async Task PrivateEvidenceAppearsOnlyInAuthorizedCaseDetailEvenAfterContentChanges()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync("Moderator");
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var anonymous = context.Factory.CreateClient();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var group = new SocialGroup { OwnerId = User(author), Name = "Private", GenreId = "rpg", Privacy = GroupPrivacy.Private, CreatedAt = DateTime.UtcNow };
        db.Add(group);
        await db.SaveChangesAsync();
        var message = new GroupMessage
        {
            GroupId = group.Id, AuthorId = User(author), Text = "Private reported content", CreatedAt = DateTime.UtcNow, ClientMessageId = Guid.NewGuid(),
        };
        db.AddRange(message, new GroupMember { GroupId = group.Id, UserId = User(reporter), JoinedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        await Report(reporter, "message", message.Id.ToString(CultureInfo.InvariantCulture), "harassment");
        var moderationCase = Assert.Single((await Page(moderator)).Items);
        var url = $"{Queue}/{moderationCase.Id}";
        Assert.DoesNotContain(message.Text, await moderator.GetStringAsync(Queue));
        await Expect(HttpStatusCode.Unauthorized, anonymous.GetAsync(Queue));
        await Expect(HttpStatusCode.Forbidden, reporter.GetAsync(Queue));
        await Expect(HttpStatusCode.Forbidden, reporter.GetAsync(url));
        Assert.Empty((await Page(author)).Items);
        await Expect(HttpStatusCode.NotFound, author.GetAsync(url));
        await Expect(HttpStatusCode.NotFound, author.PostAsJsonAsync(url + "/claim", new ClaimModerationCaseRequest(moderationCase.ConcurrencyToken)));
        await Expect(HttpStatusCode.NotFound, moderator.GetAsync($"/api/groups/{group.Id}/messages"));
        var text = message.Text;
        db.Remove(message);
        await db.SaveChangesAsync();
        using var authorized = await admin.GetAsync(url);
        Assert.True(authorized.Headers.CacheControl!.NoStore);
        var detail = (await authorized.Content.ReadFromJsonAsync<ModerationCaseDetail>())!;
        Assert.Equal(text, detail.Evidence!.Text);
        Assert.Equal(User(reporter), Assert.Single(detail.Reports.Items).ReporterId);
    }

    private static async Task<ModerationPage<ModerationCaseSummary>> Page(HttpClient client, string query = "")
        => (await client.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue + query))!;

    private static async Task<string> Report(HttpClient client, string contentType, string targetId, string reason)
    {
        using var response = await client.PostAsJsonAsync("/api/reports", new { contentType, targetId, reason });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ContentReportReceipt>())!.Id;
    }

    private static int User(HttpClient client) => int.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter).Subject, CultureInfo.InvariantCulture);

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }
}
