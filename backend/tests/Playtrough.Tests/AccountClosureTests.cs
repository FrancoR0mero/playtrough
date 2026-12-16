using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;
using Xunit;

namespace Playtrough.Tests;

public sealed class AccountClosureTests
{
    [Fact]
    public Task ClosureRequiresPasswordRevokesAccessAndRemovesActivityFromBothAccounts() =>
        VerifyClosureAsync(new GamesApiTestContext());

    [SubscriptionConfirmationMySqlFact]
    public async Task MySqlRemovesActivityAndKeepsOtherAccountsAccessible()
    {
        var connection = await SubscriptionConfirmationTests.PrepareMySqlAsync("_closure");
        await VerifyClosureAsync(new GamesApiTestContext(configure: services =>
            SubscriptionConfirmationTests.ConfigureMySql(services, connection)), useService: true);
    }

    private static async Task VerifyClosureAsync(GamesApiTestContext app, bool useService = false)
    {
        using var context = app;
        using var owner = await app.AuthenticatedClientAsync();
        using var viewer = await app.AuthenticatedClientAsync();
        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = await db.Users.Where(item => item.UserName == "games_user_1").Select(item => item.Id).SingleAsync();
        var other = await db.Users.Where(item => item.UserName == "games_user_2").Select(item => item.Id).SingleAsync();
        var now = DateTime.UtcNow;
        var game = new Game { Provider = "test", ExternalId = 115, Name = "Closure game", Slug = "closure-game", RatingCount = 2, RatingSum = 7 };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        var ownReview = new Review { UserId = id, GameId = game.Id, Rating = 3, Text = "Removed review" };
        var otherReview = new Review { UserId = other, GameId = game.Id, Rating = 4, Text = "Kept review", LikeCount = 1 };
        db.Reviews.AddRange(ownReview, otherReview);
        db.LibraryEntries.Add(new LibraryEntry { UserId = id, GameId = game.Id, AddedAt = now });
        db.Friendships.Add(new Friendship { UserLowId = Math.Min(id, other), UserHighId = Math.Max(id, other), CreatedAt = now });
        db.Set<TermsAcceptance>().Add(new TermsAcceptance { UserId = id, Version = "test-terms", AcceptedAt = now });
        await db.SaveChangesAsync();
        var entry = new TimelineEntry { UserId = other, GameId = game.Id, ReviewId = otherReview.Id, Type = TimelineEntryType.Reviewed,
            OccurredOn = DateOnly.FromDateTime(now), RecordedAt = now, CommentCount = 1 };
        db.TimelineEntries.Add(entry);
        db.ReviewReactions.Add(new ReviewReaction { UserId = id, ReviewId = otherReview.Id, Value = ReactionValue.Like });
        await db.SaveChangesAsync();
        db.TimelineEntryComments.Add(new TimelineEntryComment { AuthorId = id, EntryId = entry.Id, Text = "Removed comment" });
        var genre = await db.GroupGenres.Select(item => item.Id).FirstAsync();
        var group = new SocialGroup { OwnerId = id, Name = "Shared group", GenreId = genre, CreatedAt = now };
        var resolved = new ModerationCase
        {
            ContentOwnerId = id, ContentId = ownReview.Id, ContentType = ReportContentType.Review,
            ContentVersion = "review-v1", Status = ModerationCaseStatus.Resolved, CreatedAt = now,
        };
        db.SocialGroups.Add(group);
        db.ModerationCases.Add(resolved);
        await db.SaveChangesAsync();
        db.GroupMembers.AddRange(new GroupMember { GroupId = group.Id, UserId = id, JoinedAt = now },
            new GroupMember { GroupId = group.Id, UserId = other, JoinedAt = now.AddMinutes(1) });
        db.GroupMessages.Add(new GroupMessage { GroupId = group.Id, AuthorId = id, ClientMessageId = Guid.NewGuid(), Text = "Removed group message" });
        db.ContentReports.Add(new ContentReport
        {
            ReporterId = other, ContentOwnerId = id, ContentId = ownReview.Id, ContentType = ReportContentType.Review,
            ContentVersion = "review-v1", CaseId = resolved.Id, CreatedAt = now,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        using var wrong = await owner.PostAsJsonAsync("/api/users/me/close", new { password = "wrong-password" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Null(await db.Users.Where(item => item.Id == id).Select(item => item.ClosedAt).SingleAsync());

        if (useService)
            Assert.Equal("closed", await scope.ServiceProvider.GetRequiredService<AccountClosure>()
                .CloseAsync(id, LoginApiFactory.Password, default));
        else
        {
            using var closed = await owner.PostAsJsonAsync("/api/users/me/close", new { password = LoginApiFactory.Password });
            Assert.True(closed.IsSuccessStatusCode, await closed.Content.ReadAsStringAsync());
        }
        using var oldToken = await owner.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, oldToken.StatusCode);
        using var publicProfile = await viewer.GetAsync("/api/users/games_user_1");
        Assert.Equal(HttpStatusCode.NotFound, publicProfile.StatusCode);

        var account = await db.Users.AsNoTracking().SingleAsync(item => item.Id == id);
        Assert.NotNull(account.ClosedAt);
        Assert.Null(account.Email);
        Assert.Null(account.UserName);
        Assert.Null(account.PasswordHash);
        Assert.False(await db.RefreshTokens.AnyAsync(item => item.UserId == id));
        Assert.False(await db.LibraryEntries.AnyAsync(item => item.UserId == id));
        Assert.False(await db.Friendships.AnyAsync());
        Assert.Equal(other, await db.SocialGroups.Select(item => item.OwnerId).SingleAsync());
        Assert.Equal(other, await db.GroupMembers.Select(item => item.UserId).SingleAsync());
        Assert.False(await db.GroupMessages.AnyAsync());
        Assert.False(await db.ModerationCases.AnyAsync());
        Assert.False(await db.ContentReports.AnyAsync());
        Assert.False(await db.Set<TermsAcceptance>().AnyAsync(item => item.UserId == id));
        var preserved = await db.Reviews.SingleAsync();
        Assert.Equal(other, preserved.UserId);
        Assert.Equal(0, preserved.LikeCount);
        Assert.Equal(0, await db.TimelineEntries.Select(item => item.CommentCount).SingleAsync());
        Assert.False(await db.TimelineEntryComments.AnyAsync());
        Assert.Equal(4m, await db.Games.Select(item => item.RatingSum).SingleAsync());
    }
}
