using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Dtos.Reviews;
using Playtrough.Api.Dtos.Timeline;
using Playtrough.Api.Dtos.Users;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;
using Xunit;

namespace Playtrough.Tests;

public sealed class ContentModerationVisibilityTests
{
    [Fact]
    public async Task ReviewVisibilityChangesCountersOnceAndPreservesAuthorPrivacy()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        using var reader = await context.AuthenticatedClientAsync();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var moderation = scope.ServiceProvider.GetRequiredService<ContentModerationVisibility>();
        var game = GamePersistenceTestContext.LocalGame(DateTime.UtcNow);
        db.Add(game);
        await db.SaveChangesAsync();
        var reviews = $"/api/games/{game.Id}/reviews";
        var payload = new { rating = 4.5m, text = "Review evidence" };
        await Expect(HttpStatusCode.Created, author.PutAsJsonAsync(reviews + "/me", payload));
        var review = await db.Reviews.AsNoTracking().SingleAsync();
        var entry = await db.TimelineEntries.AsNoTracking().SingleAsync();
        var detail = $"/api/timeline/entries/{entry.Id}";
        var visibility = detail + "/visibility";
        db.Friendships.Add(new Friendship
        {
            UserLowId = Math.Min(User(author), User(reader)), UserHighId = Math.Max(User(author), User(reader)),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        Assert.Single((await reader.GetFromJsonAsync<ReviewListResponse>(reviews))!.Items);
        Assert.Contains(payload.text, await reader.GetStringAsync(detail));
        Assert.Contains(payload.text, await reader.GetStringAsync("/api/feed"));
        Assert.Equal(ModerationVisibilityResult.Changed, await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, true, default));
        Assert.Equal(ModerationVisibilityResult.Unchanged, await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, true, default));
        var hiddenList = (await reader.GetFromJsonAsync<ReviewListResponse>(reviews))!;
        Assert.Empty(hiddenList.Items);
        Assert.Equal(0, hiddenList.RatingSummary.Count);
        Assert.Equal(0m, await db.Games.Select(item => item.RatingSum).SingleAsync());
        Assert.Equal(payload.text, await db.Reviews.Select(item => item.Text).SingleAsync());
        Assert.DoesNotContain(payload.text, await reader.GetStringAsync("/api/feed"));
        Assert.DoesNotContain(payload.text, await author.GetStringAsync("/api/timeline/me"));
        await Expect(HttpStatusCode.NotFound, reader.GetAsync(detail));
        await Expect(HttpStatusCode.NotFound, author.GetAsync(reviews + "/me"));
        await Expect(HttpStatusCode.Conflict, author.PutAsJsonAsync(reviews + "/me", payload));
        await Expect(HttpStatusCode.NotFound, author.PutAsJsonAsync(visibility, new { hidden = false }));

        Assert.Equal(ModerationVisibilityResult.Changed, await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, false, default));
        await Expect(HttpStatusCode.OK, author.PutAsJsonAsync(visibility, new { hidden = true }));
        await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, true, default);
        await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, false, default);
        Assert.Equal(ModerationVisibilityResult.Unchanged, await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, false, default));
        await Expect(HttpStatusCode.NotFound, reader.GetAsync(detail));
        Assert.Contains(payload.text, await author.GetStringAsync(detail));
        Assert.Equal((1, 4.5m), await db.Games.Select(item => new ValueTuple<int, decimal>(item.RatingCount, item.RatingSum)).SingleAsync());
        await moderation.SetHiddenAsync(ReportContentType.Review, review.Id, true, default);
        await Expect(HttpStatusCode.OK, author.DeleteAsync(reviews + "/me"));
        Assert.Equal(0, await db.Games.Select(item => item.RatingCount).SingleAsync());
    }

    [Fact]
    public async Task CommentCountersAndChatHistoryRespectModerationAndRestore()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        using var reader = await context.AuthenticatedClientAsync();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var moderation = scope.ServiceProvider.GetRequiredService<ContentModerationVisibility>();
        var now = DateTime.UtcNow;
        var game = GamePersistenceTestContext.LocalGame(now);
        var group = new SocialGroup { OwnerId = User(author), Name = "Private", GenreId = "rpg", Privacy = GroupPrivacy.Private, CreatedAt = now };
        db.AddRange(game, group);
        await db.SaveChangesAsync();
        var entry = new TimelineEntry
        {
            UserId = User(author), GameId = game.Id, OccurredOn = DateOnly.FromDateTime(now),
            RecordedAt = now, Type = TimelineEntryType.Added,
        };
        db.AddRange(entry, new GroupMember { GroupId = group.Id, UserId = User(reader), JoinedAt = now },
            new GroupMember { GroupId = group.Id, UserId = User(author), JoinedAt = now });
        await db.SaveChangesAsync();
        var message = new GroupMessage
        {
            GroupId = group.Id, AuthorId = User(author), ClientMessageId = Guid.NewGuid(), Text = "Chat evidence", CreatedAt = now,
        };
        db.Add(message);
        await db.SaveChangesAsync();
        var comments = $"/api/timeline/entries/{entry.Id}/comments";
        await Expect(HttpStatusCode.Created, reader.PostAsJsonAsync(comments, new { text = "Comment evidence" }));
        var commentId = await db.TimelineEntryComments.Select(item => item.Id).SingleAsync();
        var messages = $"/api/groups/{group.Id}/messages";

        await moderation.SetHiddenAsync(ReportContentType.Comment, commentId, true, default);
        Assert.Equal(ModerationVisibilityResult.Unchanged, await moderation.SetHiddenAsync(ReportContentType.Comment, commentId, true, default));
        var hidden = (await reader.GetFromJsonAsync<CommentPageDto>(comments))!;
        Assert.Empty(hidden.Items);
        Assert.Equal(0, hidden.CommentCount);
        await Expect(HttpStatusCode.NotFound, reader.PutAsJsonAsync($"/api/timeline/comments/{commentId}", new { text = "edited" }));
        await moderation.SetHiddenAsync(ReportContentType.Comment, commentId, false, default);
        Assert.Equal(ModerationVisibilityResult.Unchanged, await moderation.SetHiddenAsync(ReportContentType.Comment, commentId, false, default));
        var restored = (await reader.GetFromJsonAsync<CommentPageDto>(comments))!;
        Assert.Equal("Comment evidence", Assert.Single(restored.Items).Text);
        Assert.Equal(1, restored.CommentCount);
        await Expect(HttpStatusCode.Created, reader.PostAsJsonAsync(comments, new { text = "Second comment" }));
        await moderation.SetHiddenAsync(ReportContentType.Comment, commentId, true, default);
        await Expect(HttpStatusCode.OK, reader.DeleteAsync($"/api/timeline/comments/{commentId}"));
        Assert.Equal(1, await db.TimelineEntries.Select(item => item.CommentCount).SingleAsync());

        Assert.Single((await reader.GetFromJsonAsync<ChatHistoryPageDto>(messages))!.Items);
        await moderation.SetHiddenAsync(ReportContentType.Message, message.Id, true, default);
        Assert.Empty((await reader.GetFromJsonAsync<ChatHistoryPageDto>(messages))!.Items);
        Assert.DoesNotContain(message.Text, await reader.GetStringAsync(messages + $"?after=0"));
        var history = scope.ServiceProvider.GetRequiredService<Playtrough.Api.Hubs.ChatHistoryService>();
        Assert.Empty((await history.ReadStateAsync(group.Id, User(reader), [message.Id], default))!);
        await moderation.SetHiddenAsync(ReportContentType.Message, message.Id, false, default);
        Assert.Equal(message.Text, Assert.Single((await reader.GetFromJsonAsync<ChatHistoryPageDto>(messages))!.Items).Text);
    }

    [Fact]
    public async Task ModeratedProfileKeepsIdentityAndDisablesKnownAvatarUrl()
    {
        using var context = new GamesApiTestContext();
        using var author = await context.AuthenticatedClientAsync();
        using var reader = await context.AuthenticatedClientAsync();
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var moderation = scope.ServiceProvider.GetRequiredService<ContentModerationVisibility>();
        var storage = scope.ServiceProvider.GetRequiredService<Playtrough.Api.Services.Interfaces.IAvatarStorage>();
        var key = await storage.SaveAsync([1, 2, 3], default);
        var authorId = User(author);
        var avatar = "/api/avatars/" + key;
        await db.Users.Where(user => user.Id == authorId).ExecuteUpdateAsync(update => update
            .SetProperty(user => user.Bio, "Bio evidence").SetProperty(user => user.AvatarFileName, key));
        await Expect(HttpStatusCode.OK, reader.GetAsync(avatar));
        await moderation.SetHiddenAsync(ReportContentType.Profile, authorId, true, default);
        var profile = (await reader.GetFromJsonAsync<ProfileDto>("/api/users/games_user_1"))!;
        Assert.Equal("games_user_1", profile.Username);
        Assert.True(profile.HiddenByModeration);
        Assert.False(profile.IsRestricted);
        Assert.Null(profile.Bio);
        Assert.Null(profile.AvatarUrl);
        Assert.Null((await author.GetFromJsonAsync<MyProfileDto>("/api/users/me"))!.Bio);
        Assert.DoesNotContain(key, await reader.GetStringAsync("/api/users/search?q=games_user_1"));
        await Expect(HttpStatusCode.NotFound, reader.GetAsync(avatar));
        await moderation.SetHiddenAsync(ReportContentType.Profile, authorId, false, default);
        await Expect(HttpStatusCode.OK, reader.GetAsync(avatar));
        Assert.Equal("Bio evidence", (await reader.GetFromJsonAsync<ProfileDto>("/api/users/games_user_1"))!.Bio);
    }

    private static int User(HttpClient client) => int.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter).Subject, CultureInfo.InvariantCulture);

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }
}
