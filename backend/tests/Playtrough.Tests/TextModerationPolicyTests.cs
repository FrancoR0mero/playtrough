using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Dtos.Timeline;
using Playtrough.Api.Models;
using Playtrough.Api.Moderation;
using Xunit;

namespace Playtrough.Tests;

public sealed class TextModerationPolicyTests
{
    private const string Queue = "/api/moderation/cases";
    private const string Rules = """{"harassment":{"reviewAt":0.55,"hideAt":0.8},"hate":{"hideAt":0.8}}""";

    [Theory]
    [InlineData(0.5499, true, false, "Allow")]
    [InlineData(0.55, true, false, "Review")]
    [InlineData(0.7999, true, false, "Review")]
    [InlineData(0.8, true, false, "Hide")]
    [InlineData(0.8, false, false, "Review")]
    [InlineData(0.0, false, true, "Review")]
    public void ThresholdsAreInclusiveAndHidingRequiresAnExplicitPolicySwitch(double score, bool hide, bool flagged, string expected)
    {
        var (recommendation, category) = TextModerationPolicy.Evaluate(Policy(hide),
            new TextModerationResult("test", flagged, new Dictionary<string, ModerationSignal> { ["harassment"] = new(flagged, score) }));
        Assert.Equal(expected, recommendation.ToString());
        Assert.Equal(expected == "Hide" ? "harassment" : null, category);
    }

    [Fact]
    public async Task AiAndHumanReportOfSameVersionShareOneCaseAndOneEvidenceSnapshot()
    {
        using var context = Configured(new SimulatedTextModerationProvider());
        using var author = await context.AuthenticatedClientAsync("Moderator");
        using var user = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await Game(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 3m, text = "Reseña para revisar" }));
        var pending = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
        await scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(default);
        var item = Assert.Single((await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue + "?source=ai"))!.Items);
        var url = $"{Queue}/{item.Id}";
        await Expect(HttpStatusCode.Forbidden, user.GetAsync(url));
        await Expect(HttpStatusCode.NotFound, author.GetAsync(url));
        await Expect(HttpStatusCode.Accepted, user.PostAsJsonAsync("/api/reports",
            new { contentType = "review", targetId = pending.ContentId.ToString(), reason = "harassment" }));
        var detail = (await moderator.GetFromJsonAsync<ModerationCaseDetail>(url))!;
        Assert.Equal("Reseña para revisar", detail.Evidence!.Text);
        Assert.Equal(1, detail.Case.ReportCount);
        Assert.Equal("high", detail.Case.Priority);
        Assert.Equal("review", detail.Analysis!.Recommendation);
        Assert.Equal(1, detail.Analysis.PolicyVersion);
        Assert.Equal(0.8, Assert.Single(detail.Analysis.Signals).Score);
        Assert.Equal(pending.ContentVersion, detail.Case.ContentVersion);
        Assert.Null(await db.ContentReports.Select(report => report.Evidence).SingleAsync());
        Assert.NotNull(await db.ModerationCases.Select(row => row.AnalysisEvidence).SingleAsync());
        Assert.Empty(await db.ModerationDecisions.ToArrayAsync());
        Assert.False(await db.Reviews.Select(review => review.HiddenByModeration).SingleAsync());
    }

    [Fact]
    public Task ReportThatReadBeforeAiOpenedTheCaseRetriesAgainstTheSameCase()
        => VerifyConcurrentReportAsync();

    [ModerationMySqlFact]
    public Task MySqlReportThatReadBeforeAiOpenedTheCaseRetriesAgainstTheSameCase()
        => VerifyConcurrentReportAsync("report");

    private static async Task VerifyConcurrentReportAsync(string? mysqlSchemaSuffix = null)
    {
        var gate = new ReportTransactionGate();
        using var context = new GamesApiTestContext(concurrent: true, configure: services =>
        {
            if (mysqlSchemaSuffix is not null) TextModerationPipelineTests.UseMySqlRaceSchema(services, mysqlSchemaSuffix);
            TextModerationPipelineTests.RegisterProvider(services, new SimulatedTextModerationProvider());
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(gate));
        });
        using var author = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await Game(db);
        const string text = "Reseña con reporte y análisis concurrentes";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text }));
        var job = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
        var body = new { contentType = "review", targetId = job.ContentId.ToString(), reason = "harassment" };

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        gate.Arm();
        var report = Expect(HttpStatusCode.Accepted, reporter.PostAsJsonAsync("/api/reports", body, deadline.Token));
        try
        {
            // The report has looked up the case and is about to insert its own.
            await gate.Entered.Task.WaitAsync(deadline.Token);
            Assert.Empty(await db.ModerationCases.ToListAsync(deadline.Token));
            await scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(deadline.Token);
            Assert.Equal(ModerationCaseSource.Ai, await db.ModerationCases.Select(row => row.Source).SingleAsync(deadline.Token));
        }
        finally { gate.Release.TrySetResult(); }
        await report;
        await Expect(HttpStatusCode.Accepted, reporter.PostAsJsonAsync("/api/reports", body, deadline.Token));

        var @case = await db.ModerationCases.AsNoTracking().SingleAsync(deadline.Token);
        var human = await db.ContentReports.AsNoTracking().SingleAsync(deadline.Token);
        var analysis = await db.ModerationAnalyses.AsNoTracking().SingleAsync(deadline.Token);
        Assert.Equal(@case.Id, human.CaseId);
        Assert.Equal(@case.Id, analysis.CaseId);
        Assert.Equal(job.ContentVersion, @case.ContentVersion);
        Assert.Equal(ModerationAnalysisStatus.Completed, analysis.Status);
        Assert.Equal(ModerationRecommendation.Review, analysis.Recommendation);
        Assert.NotNull(@case.AnalysisEvidence);
        Assert.Null(human.Evidence);
        Assert.Empty(await db.ModerationDecisions.ToListAsync(deadline.Token));
    }

    [Fact]
    public async Task AutomaticHideIsAtomicAndHumanRestorePreventsAnotherHide()
    {
        var provider = new SimulatedTextModerationProvider
        {
            OnAnalyze = (_, _) => Task.FromResult(new TextModerationResult("effective-fixture-model", true,
                new Dictionary<string, ModerationSignal> { ["harassment"] = new(true, 0.8), ["hate"] = new(true, 0.9) })),
        };
        using var context = Configured(provider);
        using var author = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ModerationPolicyVersions.Add(Policy(true));
        var game = await Game(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "Reseña de prueba con umbral automático" }));
        var entry = await db.TimelineEntries.Select(row => row.Id).SingleAsync();
        await Expect(HttpStatusCode.Created, author.PostAsJsonAsync($"/api/timeline/entries/{entry}/comments",
            new { text = "Comentario de prueba con umbral automático" }));
        var worker = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>();
        await worker.ProcessBatchAsync(default);
        await worker.ProcessBatchAsync(default);
        var hides = await db.ModerationDecisions.AsNoTracking().ToArrayAsync();
        Assert.Equal(2, hides.Length);
        Assert.All(hides, row =>
        {
            Assert.Equal("harassment", row.AutomaticCategory);
            Assert.Equal("effective-fixture-model", row.AutomaticModel);
            Assert.Equal(2, row.AutomaticPolicyVersionId);
        });
        Assert.Equal(0, await db.Games.Select(row => row.RatingCount).SingleAsync());
        Assert.Equal(0m, await db.Games.Select(row => row.RatingSum).SingleAsync());
        Assert.Equal(0, await db.TimelineEntries.Select(row => row.CommentCount).SingleAsync());
        Assert.Equal(2, await db.OutboxMessages.CountAsync(row => row.Type == "ModerationDecisionApplied"));
        var audit = (await admin.GetFromJsonAsync<ModerationPage<ModerationAuditItem>>("/api/admin/moderation/decisions?source=ai"))!;
        Assert.Equal(2, audit.Items.Count);
        Assert.All(audit.Items, row => Assert.Null(row.ActorId));

        var cases = (await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue))!.Items;
        Assert.Equal(2, cases.Count);
        foreach (var row in cases)
        {
            var claim = await Claim(moderator, row);
            var detail = (await moderator.GetFromJsonAsync<ModerationCaseDetail>($"{Queue}/{row.Id}"))!;
            Assert.True(detail.HasAutomaticHide);
            Assert.True(detail.CanRestore);
            await Expect(HttpStatusCode.Conflict, Resolve(moderator, row, claim, "dismiss"));
            await Expect(HttpStatusCode.OK, Resolve(moderator, row, claim, "restore"));
        }
        Assert.Equal(1, await db.Games.Select(row => row.RatingCount).SingleAsync());
        Assert.Equal(4m, await db.Games.Select(row => row.RatingSum).SingleAsync());
        Assert.Equal(1, await db.TimelineEntries.Select(row => row.CommentCount).SingleAsync());
        Assert.Equal(4, await db.ModerationDecisions.CountAsync());

        var old = await db.ModerationAnalyses.AsNoTracking().SingleAsync(row => row.ContentType == ReportContentType.Review);
        db.ModerationPolicyVersions.Add(new ModerationPolicyVersion { Id = 3, AutomaticHideEnabled = true, RulesJson = Rules });
        db.ModerationAnalyses.Add(new ModerationAnalysis
        {
            ContentId = old.ContentId, ContentType = old.ContentType, ContentVersion = old.ContentVersion,
            ContentHash = old.ContentHash, Revision = old.Revision, PolicyVersionId = 3, RequestedModel = old.RequestedModel,
            CreatedAt = DateTime.UtcNow, NextAttemptAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        await worker.ProcessBatchAsync(default);
        Assert.Equal(4, await db.ModerationDecisions.CountAsync());
        Assert.False(await db.Reviews.Select(row => row.HiddenByModeration).SingleAsync());
        Assert.Equal(old.CaseId, await db.ModerationAnalyses.Where(row => row.PolicyVersionId == 3).Select(row => row.CaseId).SingleAsync());
    }

    [Fact]
    public async Task ConcurrentHumanClosureLeavesContentVisibleAndKeepsOnlyItsHumanDecision()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new SimulatedTextModerationProvider
        {
            OnAnalyze = async (_, ct) => { entered.SetResult(); await release.Task.WaitAsync(ct); return SimulatedTextModerationProvider.Result; },
        };
        using var context = Configured(provider);
        using var author = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ModerationPolicyVersions.Add(Policy(true));
        var game = await Game(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "Una reseña bajo revisión" }));
        var target = await db.Reviews.Select(row => row.Id).SingleAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var analysis = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(timeout.Token);
        try
        {
            await entered.Task.WaitAsync(timeout.Token);
            await Expect(HttpStatusCode.Accepted, reporter.PostAsJsonAsync("/api/reports",
                new { contentType = "review", targetId = target.ToString(), reason = "spam" }, timeout.Token));
            var item = Assert.Single((await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue))!.Items);
            Assert.Equal("human", item.Source);
            var claim = await Claim(moderator, item);
            await Expect(HttpStatusCode.OK, Resolve(moderator, item, claim, "dismiss"));
        }
        finally { release.TrySetResult(); }
        await analysis;
        var @case = await db.ModerationCases.AsNoTracking().SingleAsync();
        Assert.Equal(ModerationCaseStatus.Dismissed, @case.Status);
        Assert.Equal(@case.Id, await db.ModerationAnalyses.Select(row => row.CaseId).SingleAsync());
        Assert.Null(@case.AnalysisEvidence);
        Assert.Equal(ModerationCaseSource.Human, (await db.ModerationDecisions.SingleAsync()).Source);
        Assert.False(await db.Reviews.Select(row => row.HiddenByModeration).SingleAsync());
    }

    [Fact]
    public async Task OutboxFailureRollsBackAutomaticEffectsAndConfirmationDoesNotRepeatThem()
    {
        using var context = Configured(new SimulatedTextModerationProvider());
        using var author = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ModerationPolicyVersions.Add(Policy(true));
        var game = await Game(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "Prueba de atomicidad" }));
        var worker = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER TestRejectAutomaticNotice BEFORE INSERT ON OutboxMessages
            WHEN NEW.Type = 'ModerationDecisionApplied'
            BEGIN SELECT RAISE(ABORT, 'simulated outbox error'); END;
            """);
        await Assert.ThrowsAsync<DbUpdateException>(() => worker.ProcessBatchAsync(default));
        Assert.Empty(await db.ModerationCases.ToArrayAsync());
        Assert.Empty(await db.ModerationDecisions.ToArrayAsync());
        Assert.False(await db.Reviews.Select(review => review.HiddenByModeration).SingleAsync());
        Assert.Equal(1, await db.Games.Select(row => row.RatingCount).SingleAsync());

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER TestRejectAutomaticNotice;");
        await db.ModerationAnalyses.ExecuteUpdateAsync(set =>
            set.SetProperty(row => row.LeaseUntil, DateTime.UtcNow.AddSeconds(-1)));
        await worker.ProcessBatchAsync(default);
        var item = Assert.Single((await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(Queue))!.Items);
        var claim = await Claim(moderator, item);
        using var response = await Resolve(moderator, item, claim, "hide");
        response.EnsureSuccessStatusCode();
        Assert.Equal("confirmHide", (await response.Content.ReadFromJsonAsync<ModerationResolutionDto>())!.Action);
        Assert.Equal(0, await db.Games.Select(row => row.RatingCount).SingleAsync());
        Assert.Equal(1, await db.OutboxMessages.CountAsync(row => row.Type == "ModerationDecisionApplied"));
        Assert.Equal(2, await db.ModerationDecisions.CountAsync());
    }

    private static GamesApiTestContext Configured(SimulatedTextModerationProvider provider)
        => new(concurrent: true, configure: services => TextModerationPipelineTests.RegisterProvider(services, provider));

    private static ModerationPolicyVersion Policy(bool hide)
        => new() { Id = 2, AutomaticHideEnabled = hide, FlaggedForReview = true, RulesJson = Rules };

    private static async Task<Game> Game(AppDbContext db)
    {
        var game = GamePersistenceTestContext.LocalGame(DateTime.UtcNow);
        db.Add(game);
        await db.SaveChangesAsync();
        return game;
    }

    private static async Task<ModerationCaseClaim> Claim(HttpClient moderator, ModerationCaseSummary item)
    {
        using var response = await moderator.PostAsJsonAsync($"{Queue}/{item.Id}/claim", new ClaimModerationCaseRequest(item.ConcurrencyToken));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ModerationCaseClaim>())!;
    }

    private static Task<HttpResponseMessage> Resolve(HttpClient moderator, ModerationCaseSummary item, ModerationCaseClaim claim, string action)
        => moderator.PostAsJsonAsync($"{Queue}/{item.Id}/resolve", new ResolveModerationCaseRequest(claim.ConcurrencyToken, action, "Revisión humana"));

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }

    private sealed class ReportTransactionGate : DbTransactionInterceptor
    {
        private int armed;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Arm() => Volatile.Write(ref armed, 1);

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref armed, 0) == 1)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
