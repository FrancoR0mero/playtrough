using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Services.Implementations;
using Xunit;

namespace Playtrough.Tests;

public sealed class ModerationAuditTests
{
    private const string Cases = "/api/moderation/cases";
    private const string Audit = "/api/admin/moderation/decisions";

    [Fact]
    public async Task OnlyAdminsCanReadAuditAndItSurvivesContentDeletion()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync("Admin");
        using var otherAdmin = await context.AuthenticatedClientAsync("Admin");
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var reporter = await context.AuthenticatedClientAsync();
        using var anonymous = context.Factory.CreateClient();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = GamePersistenceTestContext.LocalGame(DateTime.UtcNow);
        db.Games.Add(game);
        await db.SaveChangesAsync();
        var reviewUrl = $"/api/games/{game.Id}/reviews/me";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(reviewUrl, new { rating = 3m, text = "Private snapshot example" }));
        var id = await db.Reviews.Select(item => item.Id).SingleAsync();
        await Report(reporter, "review", Id(id));
        var first = await Close(moderator);
        await Expect(HttpStatusCode.OK, author.DeleteAsync(reviewUrl));

        await Report(reporter, "profile", "games_user_1");
        var recent = await Close(moderator);
        await Expect(HttpStatusCode.Unauthorized, anonymous.GetAsync(Audit));
        await Expect(HttpStatusCode.Forbidden, moderator.GetAsync(Audit));
        await Expect(HttpStatusCode.Forbidden, reporter.GetAsync(Audit));
        await Expect(HttpStatusCode.MethodNotAllowed, author.PutAsJsonAsync(Audit, new { reason = "Overwrite" }));
        await Expect(HttpStatusCode.MethodNotAllowed, author.DeleteAsync(Audit));
        await Expect(HttpStatusCode.BadRequest, author.GetAsync(Audit + "?from=2026-11-25&to=2026-11-24"));
        await Expect(HttpStatusCode.BadRequest, author.GetAsync(Audit + "?pageSize=51"));
        Assert.Empty((await otherAdmin.GetFromJsonAsync<ModerationPage<ModerationAuditItem>>(Audit + "?action=hide"))!.Items);

        var page = (await author.GetFromJsonAsync<ModerationPage<ModerationAuditItem>>(Audit + "?pageSize=1"))!;
        Assert.Equal(recent.Id, Assert.Single(page.Items).CaseId);
        Assert.False(page.Items[0].CanOpenCase);
        Assert.True(page.HasMore);
        await Expect(HttpStatusCode.NotFound, author.GetAsync($"{Cases}/{first.Id}"));

        using var response = await otherAdmin.GetAsync($"{Audit}?caseId={first.Id}&actorId={User(moderator)}&action=dismiss&source=human");
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.DoesNotContain("Private snapshot example", await response.Content.ReadAsStringAsync());
        var item = Assert.Single((await response.Content.ReadFromJsonAsync<ModerationPage<ModerationAuditItem>>())!.Items);
        Assert.True(item.CanOpenCase);
        Assert.Equal("Verified decision", item.Reason);
        Assert.Equal("games_user_3", item.ActorUsername);
        Assert.Equal(User(moderator), item.ActorId);
        Assert.Equal(first.ContentVersion, item.ContentVersion);
        Assert.Equal("inReview", item.PreviousStatus);
        Assert.Equal("dismissed", item.ResultingStatus);
        Assert.Equal(Id(id), item.ContentId);
        Assert.Equal("Private snapshot example",
            (await otherAdmin.GetFromJsonAsync<ModerationCaseDetail>($"{Cases}/{first.Id}"))!.Evidence!.Text);
    }

    [Fact]
    public async Task EvidenceExpiresWithoutRemovingReportMetadataOrReappearingAfterAnotherReport()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        using var later = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var retention = scope.ServiceProvider.GetRequiredService<ModerationEvidenceRetention>();
        await Report(reporter, "profile", "games_user_1");
        var closed = await Close(moderator);
        var closedId = long.Parse(closed.Id, CultureInfo.InvariantCulture);
        var expiry = await db.ModerationCases.Where(item => item.Id == closedId).Select(item => item.EvidenceExpiresAt).SingleAsync();
        var decisionTime = await db.ModerationDecisions.Where(item => item.CaseId == closedId).Select(item => item.CreatedAt).SingleAsync();
        Assert.Equal(decisionTime.AddDays(90), expiry);
        await retention.ClearExpiredAsync(default);
        Assert.NotNull(await db.ContentReports.Where(item => item.CaseId == closedId).Select(item => item.Evidence).SingleAsync());

        await db.ModerationCases.Where(item => item.Id == closedId).ExecuteUpdateAsync(setters =>
            setters.SetProperty(item => item.EvidenceExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        var beforeCleanup = (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Cases}/{closed.Id}"))!;
        Assert.Null(beforeCleanup.Evidence);
        Assert.True(beforeCleanup.EvidenceExpired);
        await Report(later, "profile", "games_user_1");
        Assert.Null(await db.ContentReports.Where(item => item.ReporterId == User(later)).Select(item => item.Evidence).SingleAsync());
        await Report(author, "profile", "games_user_2");
        await retention.ClearExpiredAsync(default);
        await retention.ClearExpiredAsync(default);
        Assert.Equal(2, await db.ContentReports.CountAsync(item => item.CaseId == closedId && item.Evidence == null));
        Assert.NotNull(await db.ContentReports.Where(item => item.CaseId != closedId).Select(item => item.Evidence).SingleAsync());
        Assert.Single(await db.ModerationDecisions.ToArrayAsync());
    }

    private static async Task<ModerationCaseSummary> Close(HttpClient moderator)
    {
        var @case = Assert.Single((await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Cases))!.Items);
        using var claim = await moderator.PostAsJsonAsync($"{Cases}/{@case.Id}/claim", new ClaimModerationCaseRequest(@case.ConcurrencyToken));
        claim.EnsureSuccessStatusCode();
        var token = (await claim.Content.ReadFromJsonAsync<ModerationCaseClaim>())!.ConcurrencyToken;
        await Expect(HttpStatusCode.OK, moderator.PostAsJsonAsync($"{Cases}/{@case.Id}/resolve",
            new ResolveModerationCaseRequest(token, "dismiss", "Verified decision")));
        return @case;
    }

    private static Task Report(HttpClient client, string type, string id)
        => Expect(HttpStatusCode.Accepted, client.PostAsJsonAsync("/api/reports", new { contentType = type, targetId = id, reason = "spam" }));

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var result = await request;
        Assert.Equal(status, result.StatusCode);
    }

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static int User(HttpClient client) => int.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter).Subject, CultureInfo.InvariantCulture);
}
