using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class ModerationMetricsReportsTests
{
    internal const string MySqlConnection = "PLAYTROUGHT_MOD_METRICS_TEST_MYSQL";
    private const string Route = "/api/admin/reports/moderation";

    [Fact]
    public Task ReportsCaseCohortAndFirstClosuresOnlyForAdmins()
        => VerifyAsync(clock => new GamesApiTestContext(clock: clock));

    [ModerationMetricsMySqlFact]
    public async Task MySqlAggregatesCasesAnalysesDecisionsAndAppeals()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_mod_metrics_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL moderation metrics schema.");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options;
        await using var schema = new AppDbContext(options);
        await schema.Database.EnsureCreatedAsync();
        await VerifyAsync(clock => new GamesApiTestContext(clock: clock, configure: services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(builder => builder.UseMySQL(connection.ConnectionString));
        }));
    }

    private static async Task VerifyAsync(Func<TimeProvider, GamesApiTestContext> create)
    {
        var clock = new CatalogPersistenceClock { UtcNow = new(2026, 2, 5, 12, 0, 0, TimeSpan.Zero) };
        var first = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        using var context = create(clock);
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var user = await context.AuthenticatedClientAsync();
        using var guest = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.Where(item => item.UserName == "games_user_3").Select(item => item.Id).SingleAsync();
        var pending = Case(1, ModerationCaseStatus.Open, ModerationCaseSource.Ai);
        var assisted = Case(2, ModerationCaseStatus.InReview);
        var reversed = Case(3, ModerationCaseStatus.Resolved, ModerationCaseSource.Ai);
        var dismissed = Case(4, ModerationCaseStatus.Dismissed);
        var rejected = Case(5, ModerationCaseStatus.Resolved, ModerationCaseSource.Ai);
        var human = Case(6, ModerationCaseStatus.Resolved);
        var failed = Case(7, ModerationCaseStatus.Open);
        var outside = Case(9, ModerationCaseStatus.Resolved, ModerationCaseSource.Ai, first.AddDays(2));
        db.AddRange(pending, assisted, reversed, dismissed, rejected, human, failed, outside,
            Case(8, ModerationCaseStatus.Open, ModerationCaseSource.Ai, first.AddTicks(-10)));
        await db.SaveChangesAsync();

        var pendingHide = Decision(pending, ModerationAction.Hide, ModerationCaseStatus.Open, 0,
            ModerationCaseSource.Ai, "model-b", 4, "hate");
        var reversedHide = Decision(reversed, ModerationAction.Hide, ModerationCaseStatus.Open, 0,
            ModerationCaseSource.Ai, "model-a", 3, "harassment");
        var rejectedHide = Decision(rejected, ModerationAction.Hide, ModerationCaseStatus.Open, 0, ModerationCaseSource.Ai);
        db.AddRange(pendingHide, reversedHide, rejectedHide,
            Decision(outside, ModerationAction.Hide, ModerationCaseStatus.Open, 48, ModerationCaseSource.Ai, "other-model", 3, "hate"),
            Decision(outside, ModerationAction.Restore, ModerationCaseStatus.Resolved, 49),
            Decision(reversed, ModerationAction.ConfirmHide, ModerationCaseStatus.Resolved, 4),
            Decision(reversed, ModerationAction.Restore, ModerationCaseStatus.Resolved, 9),
            Decision(dismissed, ModerationAction.Dismiss, ModerationCaseStatus.Dismissed, 2),
            Decision(human, ModerationAction.Hide, ModerationCaseStatus.Resolved, 1));
        db.AddRange(
            Analysis(assisted, ModerationAnalysisStatus.Completed),
            Analysis(assisted, ModerationAnalysisStatus.Completed),
            Analysis(failed, ModerationAnalysisStatus.Failed),
            Appeal(pendingHide, ModerationAppealStatus.Pending, null),
            Appeal(reversedHide, ModerationAppealStatus.Accepted, first.AddHours(9)),
            Appeal(rejectedHide, ModerationAppealStatus.Rejected, first.AddHours(6)));
        await db.SaveChangesAsync();

        using var unauthenticated = await guest.GetAsync(Route);
        using var deniedUser = await user.GetAsync(Route);
        using var deniedModerator = await moderator.GetAsync(Route);
        using var invalid = await admin.GetAsync(Route + "?from=2024-01-01&to=2026-02-02");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedUser.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedModerator.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var response = await admin.GetAsync(Route + "?from=2026-02-01&to=2026-02-02");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("evidence-fixture", payload);
        var report = (await response.Content.ReadFromJsonAsync<ModerationMetricsReportDto>())!;
        Assert.Equal(7, report.TotalCases);
        Assert.Equal(new ModerationStatusCount[] { new("open", 2), new("inReview", 1), new("resolved", 3), new("dismissed", 1) }, report.ByStatus);
        Assert.Equal(4, report.CasesWithFirstClosure);
        Assert.Equal(3.25d, report.AverageResolutionHours);
        Assert.Equal(4, report.AiAssistedCases);
        Assert.Equal(2, report.ReviewedAutomaticHides);
        Assert.Equal(1, report.ReversedAutomaticHides);
        Assert.Equal(new AutomaticHideBreakdownRow[]
        {
            new(null, null, null, 1, 0), new("model-a", 3, "harassment", 1, 1), new("model-b", 4, "hate", 0, 0),
        }, report.AutomaticHideBreakdown);
        using var csv = await admin.GetAsync(Route + "/export?format=csv&from=2026-02-01&to=2026-02-02");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var exported = await csv.Content.ReadAsStringAsync();
        Assert.Contains("model-a / Política 3 / harassment", exported);
        Assert.Contains("Sin registro / Política Sin registro / Sin registro", exported);
        Assert.DoesNotContain("other-model", exported);

        var empty = (await admin.GetFromJsonAsync<ModerationMetricsReportDto>(Route + "?from=2026-02-04&to=2026-02-04"))!;
        Assert.Equal(0, empty.TotalCases);
        Assert.All(empty.ByStatus, row => Assert.Equal(0, row.Count));
        Assert.Null(empty.AverageResolutionHours);
        Assert.Empty(empty.AutomaticHideBreakdown);

        ModerationCase Case(long id, ModerationCaseStatus status, ModerationCaseSource source = ModerationCaseSource.Human, DateTime? created = null)
            => new() { ContentId = id, ContentType = ReportContentType.Review, ContentOwnerId = owner, Status = status,
                Source = source, ContentVersion = "v1", CreatedAt = created ?? first, AnalysisEvidence = "evidence-fixture" };

        ModerationDecision Decision(ModerationCase item, ModerationAction action, ModerationCaseStatus status,
            int hours, ModerationCaseSource source = ModerationCaseSource.Human, string? model = null,
            int? policy = null, string? category = null)
            => new() { CaseId = item.Id, Action = action, ResultingStatus = status, CreatedAt = first.AddHours(hours),
                Source = source, ContentVersion = "v1", Reason = "evidence-fixture", AutomaticModel = model,
                AutomaticPolicyVersionId = policy, AutomaticCategory = category };

        ModerationAppeal Appeal(ModerationDecision decision, ModerationAppealStatus status, DateTime? resolvedAt)
            => new() { Decision = decision, OwnerId = owner, Status = status, CreatedAt = first, ResolvedAt = resolvedAt, Reason = "evidence-fixture" };

        ModerationAnalysis Analysis(ModerationCase item, ModerationAnalysisStatus status)
            => new() { CaseId = item.Id, ContentId = item.ContentId, ContentType = item.ContentType, Revision = Guid.NewGuid(),
                RequestedModel = "fixture", ContentVersion = "v1", ContentHash = "fixture", PolicyVersionId = 1, Status = status,
                CreatedAt = first, NextAttemptAt = first };
    }
}

public sealed class ModerationMetricsMySqlFactAttribute : FactAttribute
{
    public ModerationMetricsMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ModerationMetricsReportsTests.MySqlConnection)))
            Skip = "Requires a dedicated local MySQL moderation metrics schema.";
    }
}
