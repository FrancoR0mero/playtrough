using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;
using Xunit;

namespace Playtrough.Tests;

public sealed class ContentReportTests
{
    [Fact]
    public async Task VisibleTargetsAreReportableAndOneReporterGetsOneReceiptPerVersion()
    {
        using var context = new GamesApiTestContext(concurrent: true);
        using var reporter = await context.AuthenticatedClientAsync();
        using var author = await context.AuthenticatedClientAsync();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (review, comment, message) = await Seed(db, User(author), User(reporter));

        var duplicates = await Task.WhenAll(Send(reporter, "review", review.Id.ToString()), Send(reporter, "review", review.Id.ToString()));
        Assert.Equal(duplicates[0], duplicates[1]);
        await Send(reporter, "comment", comment.Id.ToString());
        await Send(reporter, "message", message.Id.ToString());
        await Send(reporter, "profile", "GAMES_USER_2");
        var reports = await db.ContentReports.AsNoTracking().ToListAsync();
        Assert.Equal(4, reports.Count);
        Assert.All(reports, row => Assert.Equal(User(reporter), row.ReporterId));
        var saved = Assert.Single(reports, row => row.ContentType == ReportContentType.Review);
        Assert.NotNull(saved.Evidence);
        Assert.DoesNotContain(review.Text!, saved.Evidence);
        var protector = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(ContentReportService.EvidencePurpose);
        Assert.Contains(review.Text!, protector.Unprotect(saved.Evidence));

        review.Text = "Edited review";
        await db.SaveChangesAsync();
        Assert.NotEqual(duplicates[0], await Send(reporter, "review", review.Id.ToString()));
    }

    [Fact]
    public async Task RejectsInvalidAndInaccessibleTargetsWithoutCapturingEvidence()
    {
        using var context = new GamesApiTestContext();
        using var reporter = await context.AuthenticatedClientAsync();
        using var author = await context.AuthenticatedClientAsync();
        using var outsider = await context.AuthenticatedClientAsync();
        using var guest = context.Factory.CreateClient();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (review, comment, message) = await Seed(db, User(author), User(reporter));

        await Expect(HttpStatusCode.Unauthorized, Post(guest, "review", review.Id.ToString()));
        await Expect(HttpStatusCode.BadRequest, Post(reporter, "profile", "games_user_2", "invalid"));
        await Expect(HttpStatusCode.BadRequest, Post(reporter, "unsupported", "1"));
        await Expect(HttpStatusCode.BadRequest, Post(reporter, "review", "invalid"));
        await Expect(HttpStatusCode.NotFound, Post(reporter, "review", "999995"));
        await Expect(HttpStatusCode.NotFound, Post(outsider, "message", message.Id.ToString()));
        await Expect(HttpStatusCode.NotFound, Post(author, "profile", "games_user_2"));

        await db.TimelineEntries.Where(entry => entry.Id == comment.EntryId)
            .ExecuteUpdateAsync(update => update.SetProperty(entry => entry.IsHidden, true));
        await Expect(HttpStatusCode.NotFound, Post(reporter, "comment", comment.Id.ToString()));
        message.RemovedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Expect(HttpStatusCode.NotFound, Post(reporter, "message", message.Id.ToString()));
        await db.Users.Where(user => user.Id == User(author)).ExecuteUpdateAsync(update => update
            .SetProperty(user => user.ProfileVisibility, Visibility.Private));
        await Expect(HttpStatusCode.NotFound, Post(reporter, "profile", "games_user_2"));
        await Expect(HttpStatusCode.NotFound, Post(reporter, "review", review.Id.ToString()));
        db.UserBlocks.Add(new UserBlock { BlockerId = User(author), BlockedId = User(reporter), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        await Expect(HttpStatusCode.NotFound, Post(reporter, "profile", "games_user_2"));
        Assert.False(await db.ContentReports.AnyAsync());
    }

    [Fact]
    public async Task ReportBudgetIsLimitedPerAccount()
    {
        using var context = new GamesApiTestContext(enableLimits: true);
        using var account = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync();
        for (var attempt = 0; attempt < 10; attempt++)
            await Expect(HttpStatusCode.NotFound, Post(account, "review", "999995"));
        using var limited = await Post(account, "review", "999995");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
        await Expect(HttpStatusCode.NotFound, Post(other, "review", "999995"));
    }

    private static async Task<(Review, TimelineEntryComment, GroupMessage)> Seed(AppDbContext db, int author, int reporter)
    {
        var now = DateTime.UtcNow;
        var game = GamePersistenceTestContext.LocalGame(now);
        var chat = new SocialGroup { OwnerId = author, Name = "Private", GenreId = "rpg", Privacy = GroupPrivacy.Private, CreatedAt = now };
        db.AddRange(game, chat);
        await db.SaveChangesAsync();
        var entry = new TimelineEntry
        {
            UserId = author, GameId = game.Id, OccurredOn = DateOnly.FromDateTime(now), RecordedAt = now, Type = TimelineEntryType.Added,
        };
        var review = new Review { UserId = author, GameId = game.Id, CreatedAt = now, Rating = 4, Text = "Private evidence text" };
        var message = new GroupMessage { GroupId = chat.Id, AuthorId = author, ClientMessageId = Guid.NewGuid(), Text = "Message", CreatedAt = now };
        db.AddRange(entry, review, message, new GroupMember { GroupId = chat.Id, UserId = reporter, JoinedAt = now });
        await db.SaveChangesAsync();
        var comment = new TimelineEntryComment { EntryId = entry.Id, AuthorId = author, Text = "Comment", CreatedAt = now };
        db.Add(comment);
        await db.SaveChangesAsync();
        return (review, comment, message);
    }

    private static int User(HttpClient client) => int.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter).Subject, CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> Post(HttpClient client, string contentType, string targetId, string reason = "spam")
        => client.PostAsJsonAsync("/api/reports", new { contentType, targetId, reason });

    private static async Task<string> Send(HttpClient client, string contentType, string targetId)
    {
        using var response = await Post(client, contentType, targetId);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ContentReportReceipt>())!.Id;
    }

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }
}
