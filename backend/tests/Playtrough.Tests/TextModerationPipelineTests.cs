using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Dtos.Timeline;
using Playtrough.Api.Models;
using Playtrough.Api.Moderation;
using Xunit;

namespace Playtrough.Tests;

public sealed class TextModerationPipelineTests
{
    private const string Operations = "/api/admin/moderation/analyses";

    [Fact]
    public Task ConcurrentIdenticalReviewEditsEnqueueOnlyOneAnalysisForTheWinningRevision()
        => VerifyConcurrentIdenticalReviewEditsAsync();

    [ModerationMySqlFact]
    public Task MySqlConcurrentIdenticalReviewEditsEnqueueOnlyOneAnalysisForTheWinningRevision()
        => VerifyConcurrentIdenticalReviewEditsAsync("edit");

    private static async Task VerifyConcurrentIdenticalReviewEditsAsync(string? mysqlSchemaSuffix = null)
    {
        var observer = new ReviewSqlObserver();
        var provider = new SimulatedTextModerationProvider();
        using var context = new GamesApiTestContext(concurrent: true, configure: services =>
        {
            if (mysqlSchemaSuffix is not null) UseMySqlRaceSchema(services, mysqlSchemaSuffix);
            RegisterProvider(services, provider);
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(observer));
        });
        using var author = await context.AuthenticatedClientAsync();
        using var sameAuthor = await context.LoginClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGame(db);
        var url = $"/api/games/{game.Id}/reviews/me";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(url, new { rating = 3m }));

        var bothRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        observer.AfterReviewRead = async ct =>
        {
            if (Interlocked.Increment(ref reads) == 2) bothRead.TrySetResult();
            await bothRead.Task.WaitAsync(ct);
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var edit = new { rating = 4m, text = "La misma edición en ambas solicitudes" };
        await Task.WhenAll(
            Expect(HttpStatusCode.OK, author.PutAsJsonAsync(url, edit, deadline.Token)),
            Expect(HttpStatusCode.OK, sameAuthor.PutAsJsonAsync(url, edit, deadline.Token)));

        // Both requests try to update the review. Only the winning update can enqueue its revision.
        Assert.Equal(2, observer.Commands.Count(sql => sql.StartsWith("UPDATE \"Reviews\"", StringComparison.Ordinal)
            || sql.StartsWith("UPDATE `Reviews`", StringComparison.Ordinal)));
        var review = await db.Reviews.AsNoTracking().SingleAsync(deadline.Token);
        var job = await db.ModerationAnalyses.AsNoTracking().SingleAsync(deadline.Token);
        Assert.Equal(edit.text, review.Text);
        Assert.Equal(ReportContentType.Review, job.ContentType);
        Assert.Equal(review.Id, job.ContentId);
        Assert.Equal(review.ModerationRevision, job.Revision);
        Assert.Equal(1, job.PolicyVersionId);
        Assert.Equal(4m, await db.Games.Select(row => row.RatingSum).SingleAsync(deadline.Token));
    }

    [Fact]
    public async Task PublishesImmediatelyAndDropsAnEditedOrDeletedVersionWhileProviderRuns()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new SimulatedTextModerationProvider
        {
            OnAnalyze = async (text, ct) =>
            {
                if (text == "Reseña anterior")
                {
                    entered.TrySetResult();
                    await release.Task.WaitAsync(ct);
                }
                return SimulatedTextModerationProvider.Result;
            },
        };
        using var context = CreateContext(provider);
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGame(db);
        var review = $"/api/games/{game.Id}/reviews/me";
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(review, new { rating = 4m, text = "Reseña anterior" }));
        await Expect(HttpStatusCode.OK, author.PutAsJsonAsync(review, new { rating = 4m, text = "Reseña anterior" }));
        var entry = await db.TimelineEntries.Select(item => item.Id).SingleAsync();
        var comment = await AddComment(author, entry, "Comentario anterior");
        var commentUrl = $"/api/timeline/comments/{comment}";
        Assert.Equal(2, await db.ModerationAnalyses.CountAsync());
        Assert.Empty(provider.Calls);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var processing = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(deadline.Token);
        try
        {
            await entered.Task.WaitAsync(deadline.Token);
            await Expect(HttpStatusCode.OK, author.PutAsJsonAsync(review, new { rating = 3m, text = "Reseña actual" }, deadline.Token));
            await Expect(HttpStatusCode.OK, author.DeleteAsync(commentUrl, deadline.Token));
            var revised = await AddComment(author, entry, "Comentario nuevo");
            await Expect(HttpStatusCode.OK, author.PutAsJsonAsync($"/api/timeline/comments/{revised}",
                new { text = "Comentario editado" }, deadline.Token));
        }
        finally { release.TrySetResult(); }

        await processing;
        await scope.ServiceProvider.GetRequiredService<TextModerationProcessor>().ProcessBatchAsync(deadline.Token);
        var jobs = await db.ModerationAnalyses.AsNoTracking().OrderBy(item => item.Id).ToArrayAsync(deadline.Token);
        Assert.Equal(5, jobs.Length);
        Assert.Equal(3, jobs.Count(item => item.Status == ModerationAnalysisStatus.Superseded));
        Assert.All(jobs.Where(item => item.Status == ModerationAnalysisStatus.Superseded), item => Assert.Null(item.ResultJson));
        Assert.Equal(2, jobs.Count(item => item.Status == ModerationAnalysisStatus.Completed));
        Assert.Equal(new[] { "Reseña anterior", "Reseña actual", "Comentario editado" }, provider.Calls.Select(call => call.Text));
        Assert.All(provider.Calls, call => Assert.Equal("omni-moderation-latest", call.Model));
        Assert.All(jobs.Where(item => item.Status == ModerationAnalysisStatus.Completed), item =>
        {
            Assert.Equal("fixture-model", item.Model);
            Assert.Contains("harassment", item.ResultJson!);
            Assert.DoesNotContain("Reseña", item.ResultJson!);
            Assert.DoesNotContain("Comentario", item.ResultJson!);
        });
        Assert.False(await db.Reviews.Select(item => item.HiddenByModeration).SingleAsync());
        Assert.False(await db.TimelineEntryComments.Select(item => item.HiddenByModeration).SingleAsync());
    }

    [Fact]
    public async Task RollbackOfTheJobAlsoRollsBackContentAndCounters()
    {
        using var context = CreateContext(new SimulatedTextModerationProvider());
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGame(db);
        var authorId = (await db.Users.AsNoTracking().SingleAsync()).Id;
        var entry = new TimelineEntry
        {
            GameId = game.Id, UserId = authorId, Type = TimelineEntryType.Added,
            RecordedAt = DateTime.UtcNow, OccurredOn = DateOnly.FromDateTime(DateTime.UtcNow),
        };
        db.TimelineEntries.Add(entry);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER TestRejectAnalysis BEFORE INSERT ON ModerationAnalyses
            BEGIN SELECT RAISE(ABORT, 'simulated queue write failure'); END;
            """);
        await Expect(HttpStatusCode.InternalServerError, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "Esta reseña no se guardará" }));
        await Expect(HttpStatusCode.InternalServerError, author.PostAsJsonAsync($"/api/timeline/entries/{entry.Id}/comments",
            new { text = "Este comentario tampoco" }));
        Assert.False(await db.Reviews.AnyAsync());
        Assert.False(await db.TimelineEntryComments.AnyAsync());
        Assert.False(await db.ModerationAnalyses.AnyAsync());
        Assert.Equal(0, await db.Games.Select(item => item.RatingCount).SingleAsync());
        Assert.Equal(0, await db.TimelineEntries.Select(item => item.CommentCount).SingleAsync());
    }

    [Fact]
    public async Task RecoversExpiredLeaseAndFollowsRetryAfterThenAllowsOneAdminReplay()
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        var provider = new SimulatedTextModerationProvider
        {
            OnAnalyze = (_, _) => Task.FromException<TextModerationResult>(
                new TextModerationException(TextModerationFailure.RateLimited, TimeSpan.FromSeconds(35))),
        };
        using var context = CreateContext(provider, clock);
        using var author = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>();
        var game = await AddGame(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "Análisis con cuota limitada" }));
        await db.ModerationAnalyses.ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Status, ModerationAnalysisStatus.Processing)
            .SetProperty(item => item.Attempts, 1).SetProperty(item => item.TotalAttempts, 1)
            .SetProperty(item => item.LeaseId, Guid.NewGuid()).SetProperty(item => item.LeaseUntil, clock.UtcNow.UtcDateTime.AddMinutes(-2)));

        await processor.ProcessBatchAsync(default);
        var job = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
        Assert.Equal(ModerationAnalysisStatus.RetryScheduled, job.Status);
        Assert.Equal(2, job.Attempts);
        Assert.Equal(clock.UtcNow.UtcDateTime.AddSeconds(35), job.NextAttemptAt);
        Assert.Equal("RateLimited", job.LastFailure);
        Assert.Null(job.LeaseId);
        Assert.Null(job.ResultJson);
        await processor.ProcessBatchAsync(default);
        Assert.Single(provider.Calls);
        provider.OnAnalyze = (_, _) => Task.FromException<TextModerationResult>(new TextModerationException(TextModerationFailure.Timeout));
        for (var attempt = 3; attempt <= TextModerationProcessor.MaxAttempts; attempt++)
        {
            clock.UtcNow = new DateTimeOffset(job.NextAttemptAt);
            await processor.ProcessBatchAsync(default);
            job = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
            Assert.Equal(attempt, job.Attempts);
        }
        Assert.Equal(ModerationAnalysisStatus.Failed, job.Status);
        Assert.Equal("Timeout", job.LastFailure);
        Assert.Null(job.ResultJson);
        Assert.False(await db.Reviews.Select(review => review.HiddenByModeration).SingleAsync());
        Assert.Empty(await db.ModerationDecisions.ToArrayAsync());

        await Expect(HttpStatusCode.Forbidden, moderator.GetAsync(Operations));
        await Expect(HttpStatusCode.Forbidden, moderator.PostAsync($"{Operations}/{job.Id}/requeue", null));
        var json = await admin.GetStringAsync(Operations + "?status=failed");
        Assert.DoesNotContain("Análisis con cuota limitada", json);
        var list = (await admin.GetFromJsonAsync<ModerationPage<ModerationAnalysisItem>>(Operations + "?status=failed"))!;
        var failed = Assert.Single(list.Items);
        Assert.Equal("failed", failed.Status);
        Assert.Equal(job.PolicyVersionId, failed.PolicyVersion);
        Assert.Null(failed.Recommendation);
        Assert.Null(failed.LeaseUntil);

        await Expect(HttpStatusCode.NoContent, admin.PostAsync($"{Operations}/{job.Id}/requeue", null));
        await Expect(HttpStatusCode.Conflict, admin.PostAsync($"{Operations}/{job.Id}/requeue", null));
        provider.OnAnalyze = (_, _) => Task.FromResult(SimulatedTextModerationProvider.Result);
        await processor.ProcessBatchAsync(default);
        await processor.ProcessBatchAsync(default);
        var completed = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
        Assert.Equal(ModerationAnalysisStatus.Completed, completed.Status);
        Assert.Equal(1, completed.Attempts);
        Assert.Equal(TextModerationProcessor.MaxAttempts + 1, completed.TotalAttempts);
        Assert.Equal(1, completed.RequeueCount);
        Assert.NotNull(completed.LastRequeuedById);
        Assert.Equal(5, provider.Calls.Count);
        Assert.Single(await db.ModerationCases.ToArrayAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AResultFromAnExpiredLeaseCannotApplyBeforeRecovery(bool hide)
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        var provider = new SimulatedTextModerationProvider();
        provider.OnAnalyze = (_, _) =>
        {
            if (provider.Calls.Count == 1) clock.UtcNow += TextModerationProcessor.LeaseDuration;
            return Task.FromResult(SimulatedTextModerationProvider.Result);
        };
        using var context = CreateContext(provider, clock);
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<TextModerationProcessor>();
        db.ModerationPolicyVersions.Add(new ModerationPolicyVersion
        {
            Id = 2, AutomaticHideEnabled = hide, RulesJson = hide ? """{"harassment":{"hideAt":0.8}}""" : "{}",
        });
        var game = await AddGame(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "El proveedor tarda más que la reserva." }));
        await processor.ProcessBatchAsync(default);

        var abandoned = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
        Assert.Equal(ModerationAnalysisStatus.Processing, abandoned.Status);
        Assert.Null(abandoned.ResultJson);
        Assert.Empty(await db.ModerationCases.ToArrayAsync());
        Assert.False(await db.Reviews.Select(review => review.HiddenByModeration).SingleAsync());

        await processor.ProcessBatchAsync(default);
        await processor.ProcessBatchAsync(default);
        var recovered = await db.ModerationAnalyses.AsNoTracking().SingleAsync();
        Assert.Equal(ModerationAnalysisStatus.Completed, recovered.Status);
        Assert.Equal(hide ? ModerationRecommendation.Hide : ModerationRecommendation.Allow, recovered.Recommendation);
        Assert.Equal(2, recovered.Attempts);
        Assert.Equal(2, provider.Calls.Count);
        Assert.Equal(hide ? 1 : 0, await db.ModerationDecisions.CountAsync());
        Assert.Equal(hide ? 1 : 0, await db.OutboxMessages.CountAsync(item => item.Type == "ModerationDecisionApplied"));
        Assert.Equal(hide, await db.Reviews.Select(review => review.HiddenByModeration).SingleAsync());
    }

    [Fact]
    public async Task DisabledIntegrationAndRatingOnlyCreationDoNotEnqueueText()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await AddGame(db);
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync($"/api/games/{game.Id}/reviews/me",
            new { rating = 4m, text = "El servicio está desactivado" }));
        Assert.False(await db.ModerationAnalyses.AnyAsync());

        using var enabled = CreateContext(new SimulatedTextModerationProvider());
        using var other = await enabled.AuthenticatedClientAsync();
        await using var otherScope = enabled.Factory.Services.CreateAsyncScope();
        var enabledDb = otherScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = await AddGame(enabledDb);
        await Expect(HttpStatusCode.Created, other.PutAsJsonAsync($"/api/games/{second.Id}/reviews/me", new { rating = 4m }));
        Assert.False(await enabledDb.ModerationAnalyses.AnyAsync());
    }

    private static GamesApiTestContext CreateContext(SimulatedTextModerationProvider provider, TimeProvider? clock = null)
        => new(concurrent: true, clock: clock, configure: services => RegisterProvider(services, provider));

    internal static void RegisterProvider(IServiceCollection services, SimulatedTextModerationProvider provider)
    {
        services.PostConfigure<TextModerationOptions>(options => { options.Enabled = true; options.ApiKey = "test-only"; });
        services.RemoveAll<ITextModerationProvider>();
        services.AddSingleton<ITextModerationProvider>(provider);
    }

    internal static void UseMySqlRaceSchema(IServiceCollection services, string suffix)
    {
        var connection = new MySqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(ModerationResolutionTests.MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost") ||
            !connection.Database.StartsWith("playtrought_moderation_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL schema named playtrought_moderation_test_*.");
        connection.Database += $"_{suffix}";
        using var schema = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options);
        schema.Database.EnsureCreated();
        services.RemoveAll<AppDbContext>();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
        services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection.ConnectionString));
    }

    private static async Task<Game> AddGame(AppDbContext db)
    {
        var game = GamePersistenceTestContext.LocalGame(DateTime.UtcNow);
        db.Games.Add(game);
        await db.SaveChangesAsync();
        return game;
    }

    private static async Task<string> AddComment(HttpClient user, long entry, string text)
    {
        using var response = await user.PostAsJsonAsync($"/api/timeline/entries/{entry}/comments", new { text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CommentCreatedDto>())!.Comment.Id.ToString(CultureInfo.InvariantCulture);
    }

    private static async Task Expect(HttpStatusCode expected, Task<HttpResponseMessage> operation)
    {
        using var response = await operation;
        Assert.Equal(expected, response.StatusCode);
    }
}

internal sealed class SimulatedTextModerationProvider : ITextModerationProvider
{
    internal static readonly TextModerationResult Result = new("fixture-model", true,
        new Dictionary<string, ModerationSignal> { ["harassment"] = new(true, 0.8) });
    internal ConcurrentQueue<(string Text, string? Model)> Calls { get; } = new();
    internal Func<string, CancellationToken, Task<TextModerationResult>> OnAnalyze { get; set; }
        = (_, _) => Task.FromResult(Result);

    public Task<TextModerationResult> AnalyzeAsync(string text, CancellationToken ct = default, string? model = null)
    {
        Calls.Enqueue((text, model));
        return OnAnalyze(text, ct);
    }
}
