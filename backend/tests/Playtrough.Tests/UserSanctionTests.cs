using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Auth;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class UserSanctionTests
{
    private const string Admin = "/api/admin/moderation/sanctions";
    private const string Mine = "/api/users/me/sanctions";
    private static readonly object Suspension = new { username = "games_user_1", kind = "suspension", reason = "Se incumplieron las normas", hours = 2 };

    [Fact]
    public async Task SuspensionBlocksExistingJwtAndRefreshThenExpiresWithoutChangingRole()
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        using var context = new GamesApiTestContext(clock: clock);
        using var user = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var guest = context.Factory.CreateClient();
        var previous = await LoginAsync(guest);
        await Expect(HttpStatusCode.Forbidden, moderator.PostAsJsonAsync(Admin, Suspension));
        await Expect(HttpStatusCode.Forbidden, admin.PostAsJsonAsync(Admin,
            new { username = "games_user_3", kind = "warning", reason = "Motivo" }));
        await Expect(HttpStatusCode.BadRequest, admin.PostAsJsonAsync(Admin,
            new { username = "games_user_1", kind = "suspension", reason = "Motivo", hours = 721 }));
        await Expect(HttpStatusCode.Created, admin.PostAsJsonAsync(Admin, Suspension));
        await Expect(HttpStatusCode.Conflict, admin.PostAsJsonAsync(Admin, Suspension));
        using var blocked = await user.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.True(blocked.Headers.CacheControl!.NoStore);
        var problem = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("account_suspended", problem.GetProperty("code").GetString());
        Assert.Equal("Se incumplieron las normas", problem.GetProperty("reason").GetString());
        await Expect(HttpStatusCode.Unauthorized, guest.PostAsJsonAsync("/api/auth/refresh", new { previous.RefreshToken }));
        await Expect(HttpStatusCode.Forbidden, guest.PostAsJsonAsync("/api/auth/login",
            new { identifier = "games_user_1", password = LoginApiFactory.Password }));
        await Expect(HttpStatusCode.Unauthorized, guest.PostAsJsonAsync("/api/auth/login",
            new { identifier = "games_user_1", password = "wrong" }));
        var own = (await user.GetFromJsonAsync<AccountSanctions>(Mine))!;
        Assert.Equal(clock.UtcNow.UtcDateTime.AddHours(2), own.Suspension!.EndsAt);
        Assert.Equal("active", Assert.Single(own.History.Items).Status);
        Assert.Empty((await moderator.GetFromJsonAsync<AccountSanctions>(Mine))!.History.Items);
        await Expect(HttpStatusCode.Forbidden, user.PostAsync(ChatHub.Path + "/negotiate", null));

        clock.UtcNow = clock.UtcNow.AddHours(2);
        Assert.Null((await user.GetFromJsonAsync<AccountSanctions>(Mine))!.Suspension);
        await Expect(HttpStatusCode.OK, user.GetAsync("/api/users/me"));
        await Expect(HttpStatusCode.Unauthorized, guest.PostAsJsonAsync("/api/auth/refresh", new { previous.RefreshToken }));
        Assert.Equal("User", (await LoginAsync(guest)).User.Role);
    }

    [Fact]
    public async Task SuspensionClosesBothHubsPreventsQueuedSendAndCanBeReviewedOnce()
    {
        using var context = new GamesApiTestContext(concurrent: true);
        using var user = await context.AuthenticatedClientAsync();
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var create = await user.PostAsJsonAsync("/api/groups",
            new { name = "Chat de pruebas", description = "Prueba de sanción", genreId = "rpg",
                subgenreIds = new[] { "jrpg" }, privacy = "public" });
        create.EnsureSuccessStatusCode();
        var group = (await create.Content.ReadFromJsonAsync<GroupDto>())!.Id;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var chat = await ChatLiveTests.Socket.OpenAsync(context, user, deadline.Token);
        using var bell = await ChatLiveTests.Socket.OpenAsync(context, user, deadline.Token, NotificationHub.Path);
        await chat.JoinAsync(group);

        await using var scope = context.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var connections = services.GetRequiredService<ChatConnections>();
        var userId = User(user);
        const string queuedConnection = "queued-suspension-test";
        Assert.True(connections.Subscribe(queuedConnection, group, userId));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = connections.InGroupAsync(group, async () => { await release.Task; return true; }, deadline.Token);
        try
        {
            var queued = services.GetRequiredService<ChatMessageService>().SendAsync(
                group, userId, queuedConnection, Guid.NewGuid(), "Mensaje pendiente", deadline.Token);
            Assert.False(queued.IsCompleted);
            using var response = await admin.PostAsJsonAsync(Admin, Suspension, deadline.Token);
            response.EnsureSuccessStatusCode();
            var issued = (await response.Content.ReadFromJsonAsync<ManagedSanction>())!;
            release.SetResult();
            await gate;
            var denied = await Assert.ThrowsAsync<HubException>(() => queued);
            Assert.Equal("account_suspended", denied.Message);
            await Task.WhenAll(chat.WaitForDisconnectAsync(), bell.WaitForDisconnectAsync());
            var db = services.GetRequiredService<AppDbContext>();
            Assert.False(await db.GroupMessages.AnyAsync());
            Assert.False(await db.OutboxMessages.AnyAsync(row => row.Type == "ChatMessageCreated"));

            var review = $"{Admin}/{issued.Sanction.Id}/review";
            await Expect(HttpStatusCode.NoContent, admin.PostAsJsonAsync(review, new { reason = "Revisión completada" }));
            await Expect(HttpStatusCode.Conflict, admin.PostAsJsonAsync(review, new { reason = "Repetida" }));
            var history = (await user.GetFromJsonAsync<AccountSanctions>(Mine))!;
            Assert.Null(history.Suspension);
            Assert.Equal("reviewed", Assert.Single(history.History.Items).Status);
            Assert.Equal(User(admin), (await db.UserSanctions.AsNoTracking().SingleAsync()).ReviewedById);
        }
        finally
        {
            release.TrySetResult();
            connections.Disconnect(queuedConnection);
        }
    }

    [Fact]
    public async Task ManualAndCaseWarningsEnterTheAccountHistoryWithoutBlockingAccess()
    {
        using var context = new GamesApiTestContext();
        using var user = await context.AuthenticatedClientAsync();
        using var reporter = await context.AuthenticatedClientAsync();
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var admin = await context.AuthenticatedClientAsync("Admin");
        await Expect(HttpStatusCode.Created, admin.PostAsJsonAsync(Admin,
            new { username = "games_user_1", kind = "warning", reason = "Advertencia manual" }));
        await Expect(HttpStatusCode.Accepted, reporter.PostAsJsonAsync("/api/reports",
            new { contentType = "profile", targetId = "games_user_1", reason = "spam" }));
        const string cases = "/api/moderation/cases";
        var item = Assert.Single((await moderator.GetFromJsonAsync<ModerationPage<ModerationCaseSummary>>(cases))!.Items);
        using var claim = await moderator.PostAsJsonAsync($"{cases}/{item.Id}/claim", new ClaimModerationCaseRequest(item.ConcurrencyToken));
        claim.EnsureSuccessStatusCode();
        var claimed = (await claim.Content.ReadFromJsonAsync<ModerationCaseClaim>())!;
        await Expect(HttpStatusCode.OK, moderator.PostAsJsonAsync($"{cases}/{item.Id}/resolve",
            new ResolveModerationCaseRequest(claimed.ConcurrencyToken, "warn", "Advertencia del caso")));
        var own = (await user.GetFromJsonAsync<AccountSanctions>(Mine))!;
        Assert.Null(own.Suspension);
        Assert.Equal(2, own.History.Items.Count);
        Assert.All(own.History.Items, item => Assert.Equal("warning", item.Kind));
        Assert.DoesNotContain(own.History.Items, item => item.Reason == "Advertencia del caso");
        await Expect(HttpStatusCode.OK, user.GetAsync("/api/users/me"));
        using var scope = context.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await db.UserSanctions.Where(item => item.DecisionId != null).ToArrayAsync());
    }

    private static async Task<LoginResponseDto> LoginAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login",
            new { identifier = "games_user_1", password = LoginApiFactory.Password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponseDto>())!;
    }

    private static int User(HttpClient client) => int.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter).Subject, CultureInfo.InvariantCulture);

    private static async Task Expect(HttpStatusCode expected, Task<HttpResponseMessage> pending)
    {
        using var response = await pending;
        Assert.Equal(expected, response.StatusCode);
    }
}
