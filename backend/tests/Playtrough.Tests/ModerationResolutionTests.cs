using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Auth;
using Playtrough.Api.Dtos.Notifications;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Dtos.Reviews;
using Playtrough.Api.Dtos.Timeline;
using Playtrough.Api.Events;
using Playtrough.Api.Models;
using Playtrough.Api.Moderation;
using Playtrough.Api.Services.Implementations;
using Xunit;

namespace Playtrough.Tests;

public sealed class ModerationResolutionTests
{
    private const string Queue = "/api/moderation/cases";
    private const string MyModeration = "/api/users/me/moderation";
    internal const string MySqlTestConnection = "PLAYTROUGHT_MODERATION_TEST_MYSQL";

    [Fact]
    public async Task ReviewCanBeHiddenAndRestoredOnceAndOnlyByItsAssignedModerator()
    {
        using var context = new GamesApiTestContext(concurrent: true);
        using var author = await context.AuthenticatedClientAsync("Moderator");
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await VerifyConcurrentReviewAsync(db, author, reporter, moderator, admin);
    }

    [ModerationMySqlFact]
    public async Task MySqlCommitsOnlyOneConcurrentResolutionAndRestoresRatingTotals()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if ((connection.Server is not ("127.0.0.1" or "localhost")) ||
            !connection.Database.StartsWith("playtrought_moderation_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL schema named playtrought_moderation_test_*.");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options;
        await using var schema = new AppDbContext(options);
        await schema.Database.EnsureCreatedAsync();

        var provider = new SimulatedTextModerationProvider();
        using var fixture = new LoginApiFactory();
        using var factory = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(configuration => configuration.UseMySQL(connection.ConnectionString));
            TextModerationPipelineTests.RegisterProvider(services, provider);
        }));
        using var author = await MySqlAccountAsync(factory, "case_author", "Moderator");
        using var reporter = await MySqlAccountAsync(factory, "case_reporter", "User");
        using var moderator = await MySqlAccountAsync(factory, "case_moderator", "Moderator");
        using var admin = await MySqlAccountAsync(factory, "case_admin", "Admin");
        await VerifyConcurrentReviewAsync(schema, author, reporter, moderator, admin);
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(default);
        var analysis = await schema.ModerationAnalyses.AsNoTracking().SingleAsync();
        Assert.Equal(ModerationAnalysisStatus.Completed, analysis.Status);
        Assert.Equal("Reported review", Assert.Single(provider.Calls).Text);
        Assert.Equal(await schema.ModerationCases.Select(item => item.ContentVersion).SingleAsync(), analysis.ContentVersion);
        await schema.ModerationCases.ExecuteUpdateAsync(setters =>
            setters.SetProperty(item => item.EvidenceExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        await new ModerationEvidenceRetention(schema, TimeProvider.System).ClearExpiredAsync(default);
        Assert.Null(await schema.ContentReports.Select(item => item.Evidence).SingleAsync());
        Assert.Equal(2, await schema.ModerationDecisions.CountAsync());

        using var policyResponse = await admin.PutAsJsonAsync("/api/admin/moderation/policy",
            new UpdateModerationPolicy(1, true, true, true, [new("harassment", null, 0.8m)]));
        policyResponse.EnsureSuccessStatusCode();
        var published = (await policyResponse.Content.ReadFromJsonAsync<ModerationPolicySettings>())!.Current;
        Assert.Equal(1, published.PreviousVersionId);
        Assert.Equal(User(admin), published.CreatedById);
        var entry = await schema.TimelineEntries.Select(item => item.Id).SingleAsync();
        await Expect(HttpStatusCode.Created, author.PostAsJsonAsync($"/api/timeline/entries/{entry}/comments",
            new { text = "Comentario para moderación automática" }));
        var expired = DateTime.UtcNow.AddMinutes(-2);
        var abandonedLease = Guid.NewGuid();
        await schema.ModerationAnalyses.Where(item => item.PolicyVersionId == published.Id).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, ModerationAnalysisStatus.Processing)
            .SetProperty(item => item.Attempts, 1).SetProperty(item => item.TotalAttempts, 1)
            .SetProperty(item => item.LeaseId, abandonedLease).SetProperty(item => item.LeaseUntil, expired));
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(default);
        Assert.Equal(0, await schema.TimelineEntries.Select(item => item.CommentCount).SingleAsync());
        var autoCase = await schema.ModerationCases.AsNoTracking().SingleAsync(item => item.Source == ModerationCaseSource.Ai);
        Assert.Equal(ModerationCaseStatus.Open, autoCase.Status);
        var recovered = await schema.ModerationAnalyses.AsNoTracking().SingleAsync(item => item.PolicyVersionId == published.Id);
        Assert.Equal(autoCase.Id, recovered.CaseId);
        Assert.Equal(2, recovered.Attempts);
        Assert.Equal(1, await schema.ModerationDecisions.CountAsync(item => item.Source == ModerationCaseSource.Ai));
        var hiddenComment = Assert.Single((await Mine(author)).Items, item => item.ContentType == "comment");
        Assert.Equal("ai", hiddenComment.Source);
        await Expect(HttpStatusCode.Created, SubmitAppeal(author, hiddenComment.DecisionId));
        var pendingCases = await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>($"{Queue}?appealsOnly=true");
        var automatic = Assert.Single(pendingCases!.Items);
        Assert.True(automatic.HasPendingAppeal);
        await Expect(HttpStatusCode.NoContent, ReviewAppeal(moderator, automatic, true));
        Assert.Equal(1, await schema.TimelineEntries.Select(item => item.CommentCount).SingleAsync());
        var restoredComment = Assert.Single((await Mine(author)).Items, item => item.ContentType == "comment");
        Assert.Equal("accepted", restoredComment.Appeal!.Status);
        Assert.True(restoredComment.Restored);
        await Expect(HttpStatusCode.Created, admin.PostAsJsonAsync("/api/admin/moderation/sanctions",
            new { username = "case_reporter", kind = "suspension", reason = "MySQL test", hours = 4 }));
        await Expect(HttpStatusCode.Forbidden, reporter.GetAsync("/api/users/me"));
        Assert.Equal("active", Assert.Single((await reporter.GetFromJsonAsync<AccountSanctions>("/api/users/me/sanctions"))!.History.Items).Status);
        Assert.False(await schema.RefreshTokens.AnyAsync(token => token.UserId == User(reporter) && token.RevokedAt == null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OwnerCanAppealAnExistingHideOnceAndModeratorNotifiesTheOutcome(bool accept)
    {
        using var context = new GamesApiTestContext(concurrent: true, runOutboxWorker: false);
        using var author = await context.AuthenticatedClientAsync("Moderator");
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var secondModerator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGameAsync(db);
        var reviews = $"/api/games/{game.Id}/reviews";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(reviews + "/me", new { rating = 4.5m, text = "Private evidence" }));
        await ReportAsync(reporter, "review", Id(await db.Reviews.Select(item => item.Id).SingleAsync()));
        var item = await FindAsync(moderator, "review");
        var claim = await ClaimAsync(moderator, item);
        var hidden = await Success(Resolve(moderator, item.Id, claim.ConcurrencyToken, "hide", "Internal policy rationale"));

        Assert.Empty((await Mine(reporter)).Items);
        var ownerRow = Assert.Single((await Mine(author)).Items);
        Assert.True(ownerRow.CanAppeal);
        Assert.Equal(hidden.DecisionId, ownerRow.DecisionId);
        var serialized = await author.GetStringAsync(MyModeration);
        Assert.DoesNotContain("Private evidence", serialized);
        Assert.DoesNotContain("Internal policy rationale", serialized);
        Assert.DoesNotContain("reporterId", serialized);
        await Expect(HttpStatusCode.NotFound, SubmitAppeal(reporter, hidden.DecisionId));
        await Expect(HttpStatusCode.NotFound, SubmitAppeal(author, "9223372036854775807"));

        var requests = await Task.WhenAll(SubmitAppeal(author, hidden.DecisionId), SubmitAppeal(author, hidden.DecisionId));
        using var created = Assert.Single(requests, result => result.StatusCode == HttpStatusCode.Created);
        using var conflict = Assert.Single(requests, result => result.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("pending", Assert.Single((await Mine(author)).Items).Appeal!.Status);
        var summaries = (await secondModerator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue))!;
        var pending = Assert.Single(summaries.Items);
        Assert.True(pending.HasPendingAppeal);
        Assert.NotEqual(hidden.ConcurrencyToken, pending.ConcurrencyToken);
        await Expect(HttpStatusCode.NotFound, ReviewAppeal(author, pending, accept));
        await Expect(HttpStatusCode.Forbidden, ReviewAppeal(reporter, pending, accept));
        await Expect(HttpStatusCode.Conflict, ReviewAppeal(secondModerator, pending with { ConcurrencyToken = hidden.ConcurrencyToken }, accept));
        var resolutionRequests = await Task.WhenAll(ReviewAppeal(secondModerator, pending, accept), ReviewAppeal(moderator, pending, accept));
        using var resolved = Assert.Single(resolutionRequests, result => result.StatusCode == HttpStatusCode.NoContent);
        using var lostRace = Assert.Single(resolutionRequests, result => result.StatusCode == HttpStatusCode.Conflict);
        await Expect(HttpStatusCode.Conflict, SubmitAppeal(author, hidden.DecisionId));

        var final = Assert.Single((await Mine(author)).Items);
        Assert.False(final.CanAppeal);
        Assert.Equal(accept, final.Restored);
        Assert.Equal(accept ? "accepted" : "rejected", final.Appeal!.Status);
        Assert.NotNull(final.Appeal.ResolvedAt);
        Assert.Empty((await secondModerator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue))!.Items);
        Assert.Equal(accept ? 4.5m : 0m, await db.Games.Select(g => g.RatingSum).SingleAsync());
        Assert.Equal(accept ? 2 : 1, await db.ModerationDecisions.CountAsync());
        Assert.Equal(1, await db.OutboxMessages.CountAsync(message => message.Type == nameof(ModerationAppealResolved)));
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(default);
        var inbox = await Inbox(author);
        Assert.Equal(2, inbox.Count);
        Assert.Contains(inbox, notice => notice.Message == "Se resolvió tu apelación de moderación." && notice.Destination == "/account/moderation");
        Assert.Empty(await Inbox(reporter));
    }

    private static async Task<ModerationPage<AccountModerationItem>> Mine(HttpClient owner)
        => (await owner.GetFromJsonAsync<ModerationPage<AccountModerationItem>>(MyModeration))!;

    private static Task<HttpResponseMessage> SubmitAppeal(HttpClient owner, string decisionId)
        => owner.PostAsJsonAsync($"{MyModeration}/{decisionId}/appeal", new { reason = "Quisiera solicitar una segunda revisión." });

    private static Task<HttpResponseMessage> ReviewAppeal(HttpClient moderator, ModerationCaseSummary item, bool accept)
        => moderator.PostAsJsonAsync($"{Queue}/{item.Id}/appeal/review",
            new { item.ConcurrencyToken, accept, reason = "Motivo interno de la revisión." });

    private static async Task VerifyConcurrentReviewAsync(AppDbContext db, HttpClient author, HttpClient reporter, HttpClient moderator, HttpClient admin)
    {
        var game = await AddGameAsync(db);
        var reviews = $"/api/games/{game.Id}/reviews";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(reviews + "/me", new { rating = 4.5m, text = "Reported review" }));
        var target = await db.Reviews.Where(item => item.GameId == game.Id).Select(item => item.Id).SingleAsync();
        await ReportAsync(reporter, "review", Id(target));
        var item = await FindAsync(moderator, "review");
        await Expect(HttpStatusCode.Forbidden, Resolve(reporter, item.Id, item.ConcurrencyToken, "hide"));
        await Expect(HttpStatusCode.NotFound, Resolve(author, item.Id, item.ConcurrencyToken, "hide"));
        await Expect(HttpStatusCode.Conflict, Resolve(moderator, item.Id, item.ConcurrencyToken, "hide"));
        var claimed = await ClaimAsync(moderator, item);
        await Expect(HttpStatusCode.Conflict, Resolve(admin, item.Id, claimed.ConcurrencyToken, "hide"));
        await Expect(HttpStatusCode.Conflict, Resolve(moderator, item.Id, item.ConcurrencyToken, "hide"));
        await Expect(HttpStatusCode.BadRequest, Resolve(moderator, item.Id, claimed.ConcurrencyToken, "hide", "   "));
        await Expect(HttpStatusCode.BadRequest, Resolve(moderator, item.Id, claimed.ConcurrencyToken, "delete"));
        await Expect(HttpStatusCode.BadRequest, Resolve(moderator, item.Id, claimed.ConcurrencyToken, "hide", new string('x', 501)));

        var requests = await Task.WhenAll(Resolve(moderator, item.Id, claimed.ConcurrencyToken, "hide", "  Norma de comunidad  "),
            Resolve(moderator, item.Id, claimed.ConcurrencyToken, "hide", "  Norma de comunidad  "));
        using var winner = Assert.Single(requests, response => response.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(requests, response => response.StatusCode == HttpStatusCode.Conflict);
        var hidden = (await winner.Content.ReadFromJsonAsync<ModerationResolutionDto>())!;
        Assert.Equal("hiddenByModeration", hidden.Visibility);
        Assert.Equal("resolved", hidden.Status);
        Assert.NotEqual(claimed.ConcurrencyToken, hidden.ConcurrencyToken);
        var rating = (await moderator.GetFromJsonAsync<ReviewListResponse>(reviews))!;
        Assert.Empty(rating.Items);
        Assert.Equal(0, rating.RatingSummary.Count);
        Assert.Equal(0m, await db.Games.Where(item => item.Id == game.Id).Select(item => item.RatingSum).SingleAsync());
        var decision = await db.ModerationDecisions.AsNoTracking().SingleAsync();
        Assert.Equal(User(moderator), decision.ActorId);
        Assert.Equal(item.ContentVersion, decision.ContentVersion);
        Assert.Equal(ModerationCaseSource.Human, decision.Source);
        Assert.Equal("Norma de comunidad", decision.Reason);
        Assert.Equal(ModerationCaseStatus.InReview, decision.PreviousStatus);
        Assert.Equal(ModerationCaseStatus.Resolved, decision.ResultingStatus);
        Assert.Equal(ModerationContentState.Visible, decision.PreviousVisibility);
        Assert.Equal(ModerationContentState.HiddenByModeration, decision.ResultingVisibility);
        Assert.Equal(nameof(ModerationDecisionApplied), await db.OutboxMessages.Select(outbox => outbox.Type).SingleAsync());
        Assert.Equal("Reported review", (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{item.Id}"))!.Evidence!.Text);

        await Expect(HttpStatusCode.Conflict, Resolve(moderator, item.Id, claimed.ConcurrencyToken, "restore"));
        var restored = await Success(Resolve(moderator, item.Id, hidden.ConcurrencyToken, "restore"));
        Assert.Equal("visible", restored.Visibility);
        Assert.Equal("resolved", restored.Status);
        await Expect(HttpStatusCode.Conflict, Resolve(moderator, item.Id, restored.ConcurrencyToken, "restore"));
        Assert.Equal(2, await db.ModerationDecisions.CountAsync());
        Assert.Equal(2, await db.OutboxMessages.CountAsync());
        var restoredRating = (await moderator.GetFromJsonAsync<ReviewListResponse>(reviews))!;
        Assert.Single(restoredRating.Items);
        Assert.Equal(1, restoredRating.RatingSummary.Count);
        Assert.Equal(4.5m, await db.Games.Where(item => item.Id == game.Id).Select(item => item.RatingSum).SingleAsync());
    }

    [Fact]
    public async Task WarnAndDismissPreserveEvidenceAndNotifyOnlyTheIntendedAccounts()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        using var secondReporter = await context.AuthenticatedClientAsync();
        using var lateReporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGameAsync(db);
        var reviewUrl = $"/api/games/{game.Id}/reviews/me";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(reviewUrl, new { rating = 5m, text = "First version" }));
        var target = Id(await db.Reviews.Select(item => item.Id).SingleAsync());
        await ReportAsync(reporter, "review", target);
        var original = await FindAsync(moderator, "review");
        var originalClaim = await ClaimAsync(moderator, original);

        await Expect(HttpStatusCode.OK, author.PutAsJsonAsync(reviewUrl, new { rating = 3m, text = "Second version" }));
        using (var stale = await Resolve(moderator, original.Id, originalClaim.ConcurrencyToken, "hide"))
            await GamesEndpointsTests.AssertProblemAsync(stale, HttpStatusCode.Conflict, "moderation_content_changed");
        Assert.Empty(await db.ModerationDecisions.ToArrayAsync());
        Assert.Empty(await db.OutboxMessages.ToArrayAsync());
        var warning = await Success(Resolve(moderator, original.Id, originalClaim.ConcurrencyToken, "warn"));
        Assert.Equal("visible", warning.Visibility);
        Assert.Equal(3m, await db.Games.Select(item => item.RatingSum).SingleAsync());

        await ReportAsync(reporter, "review", target);
        await ReportAsync(secondReporter, "review", target);
        var next = await FindAsync(moderator, "review");
        var nextClaim = await ClaimAsync(moderator, next);
        var dismissal = await Success(Resolve(moderator, next.Id, nextClaim.ConcurrencyToken, "dismiss"));
        Assert.Equal("dismissed", dismissal.Status);
        await ReportAsync(lateReporter, "review", target);
        await Expect(HttpStatusCode.OK, author.DeleteAsync(reviewUrl));
        Assert.Equal("First version", (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{original.Id}"))!.Evidence!.Text);
        Assert.Equal("Second version", (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{next.Id}"))!.Evidence!.Text);

        var worker = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
        await worker.ProcessBatchAsync(default);
        Assert.Contains("advertencia", Assert.Single(await Inbox(author)).Message);
        Assert.Contains("sin aplicar medidas", Assert.Single(await Inbox(reporter)).Message);
        Assert.Contains("sin aplicar medidas", Assert.Single(await Inbox(secondReporter)).Message);
        Assert.Empty(await Inbox(lateReporter));
        Assert.Empty(await Inbox(moderator));
    }

    [Fact]
    public async Task FailureSavingOutboxRollsBackCaseDecisionAndCommentCounter()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGameAsync(db);
        var now = DateTime.UtcNow;
        var entry = new TimelineEntry
        {
            UserId = User(author), GameId = game.Id, OccurredOn = DateOnly.FromDateTime(now), RecordedAt = now, Type = TimelineEntryType.Added,
        };
        db.Add(entry);
        await db.SaveChangesAsync();
        var route = $"/api/timeline/entries/{entry.Id}/comments";
        await Expect(HttpStatusCode.Created, author.PostAsJsonAsync(route, new { text = "Reported comment" }));
        await ReportAsync(reporter, "comment", Id(await db.TimelineEntryComments.Select(item => item.Id).SingleAsync()));
        var item = await FindAsync(moderator, "comment");
        var claim = await ClaimAsync(moderator, item);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER TestRejectModerationNotice BEFORE INSERT ON OutboxMessages
            WHEN NEW.Type = 'ModerationDecisionApplied'
            BEGIN SELECT RAISE(ABORT, 'simulated outbox failure'); END;
            """);
        await Expect(HttpStatusCode.InternalServerError, Resolve(moderator, item.Id, claim.ConcurrencyToken, "hide"));
        var failed = await FindAsync(moderator, "comment");
        Assert.Equal("inReview", failed.Status);
        Assert.Equal(claim.ConcurrencyToken, failed.ConcurrencyToken);
        Assert.Empty(await db.ModerationDecisions.ToArrayAsync());
        Assert.False(await db.OutboxMessages.AnyAsync(message => message.Type == nameof(ModerationDecisionApplied)));
        var comments = (await reporter.GetFromJsonAsync<CommentPageDto>(route))!;
        Assert.Equal("Reported comment", Assert.Single(comments.Items).Text);
        Assert.Equal(1, comments.CommentCount);

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER TestRejectModerationNotice;");
        var hidden = await Success(Resolve(moderator, item.Id, claim.ConcurrencyToken, "hide"));
        Assert.Equal(0, (await reporter.GetFromJsonAsync<CommentPageDto>(route))!.CommentCount);
        await Success(Resolve(moderator, item.Id, hidden.ConcurrencyToken, "restore"));
        Assert.Equal(1, (await reporter.GetFromJsonAsync<CommentPageDto>(route))!.CommentCount);

        await Expect(HttpStatusCode.OK, author.DeleteAsync($"/api/timeline/comments/{await db.TimelineEntryComments.Select(row => row.Id).SingleAsync()}"));
        Assert.Equal("Reported comment", (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{item.Id}"))!.Evidence!.Text);
    }

    private static async Task<HttpClient> MySqlAccountAsync(WebApplicationFactory<Program> factory, string username, string role)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = username, Email = $"{username}@example.com", EmailConfirmed = true };
            var result = await users.CreateAsync(user, LoginApiFactory.Password);
            Assert.True(result.Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { identifier = username, password = LoginApiFactory.Password });
        login.EnsureSuccessStatusCode();
        var response = (await login.Content.ReadFromJsonAsync<LoginResponseDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.AccessToken);
        return client;
    }

    private static async Task<Game> AddGameAsync(AppDbContext db)
    {
        var game = GamePersistenceTestContext.LocalGame(DateTime.UtcNow);
        db.Games.Add(game);
        await db.SaveChangesAsync();
        return game;
    }

    private static Task ReportAsync(HttpClient client, string type, string target)
        => Expect(HttpStatusCode.Accepted, client.PostAsJsonAsync("/api/reports", new { contentType = type, targetId = target, reason = "spam" }));

    private static async Task<ModerationCaseSummary> FindAsync(HttpClient moderator, string type)
        => Assert.Single((await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>($"{Queue}?contentType={type}"))!.Items);

    private static async Task<ModerationCaseClaim> ClaimAsync(HttpClient moderator, ModerationCaseSummary item)
    {
        using var response = await moderator.PostAsJsonAsync($"{Queue}/{item.Id}/claim", new ClaimModerationCaseRequest(item.ConcurrencyToken));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ModerationCaseClaim>())!;
    }

    private static Task<HttpResponseMessage> Resolve(HttpClient client, string id, Guid token, string action, string reason = "Norma de comunidad")
        => client.PostAsJsonAsync($"{Queue}/{id}/resolve", new ResolveModerationCaseRequest(token, action, reason));

    private static async Task<ModerationResolutionDto> Success(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ModerationResolutionDto>())!;
    }

    private static async Task<IReadOnlyList<NotificationItemDto>> Inbox(HttpClient client)
        => (await client.GetFromJsonAsync<NotificationPageDto>("/api/notifications"))!.Items;

    private static int User(HttpClient client) => int.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter).Subject, CultureInfo.InvariantCulture);

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }
}

public sealed class ModerationMySqlFactAttribute : FactAttribute
{
    public ModerationMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ModerationResolutionTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local MySQL schema.";
    }
}
