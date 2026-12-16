using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Xunit;

namespace Playtrough.Tests;

public sealed class AccountPaymentsTests
{
    private const string Route = "/api/payments/me";

    [Fact]
    public async Task HistoryIsPrivateAndPaginatesByPeriodAndIdAcrossSubscriptions()
    {
        using var context = new GamesApiTestContext();
        using var guest = context.Factory.CreateClient();
        using var owner = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync("Admin");
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ownerId = await db.Users.Where(user => user.UserName == "games_user_1").Select(user => user.Id).SingleAsync();
        var otherId = await db.Users.Where(user => user.UserName == "games_user_2").Select(user => user.Id).SingleAsync();
        var planId = await db.SubscriptionPlans.Where(plan => plan.Code == SubscriptionPlanCode.Premium).Select(plan => plan.Id).SingleAsync();
        var previous = new UserSubscription { UserId = ownerId, PlanId = planId, Status = UserSubscriptionStatus.Expired };
        var current = new UserSubscription { UserId = ownerId, PlanId = planId, Status = UserSubscriptionStatus.Active };
        var unrelated = new UserSubscription { UserId = otherId, PlanId = planId, Status = UserSubscriptionStatus.Active };
        db.UserSubscriptions.AddRange(previous, current, unrelated);
        await db.SaveChangesAsync();

        var day = new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc);
        db.PaymentRecords.AddRange(
            Payment(current.Id, "mercadopago", "A", "rejected", 8500m, "ARS", day),
            Payment(previous.Id, "mercadopago", "B", "refunded", 12.34m, "USD", day),
            Payment(previous.Id, "mercadopago", "C", "approved", 8500m, "ARS", day.AddMonths(-1)),
            Payment(unrelated.Id, "mercadopago", "D", "charged_back", 8500m, "ARS", day.AddMonths(1)));
        await db.SaveChangesAsync();

        using var unauthorized = await guest.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        using var firstResponse = await owner.GetAsync($"{Route}?limit=1");
        Assert.True(firstResponse.Headers.CacheControl?.NoStore);
        var body = await firstResponse.Content.ReadFromJsonAsync<JsonElement>();
        var first = body.Deserialize<PaymentHistoryPageDto>(JsonSerializerOptions.Web)!;
        var payment = Assert.Single(first.Items);
        Assert.Equal(new PaymentHistoryItemDto(day, "refunded", 12.34m, "USD", "mercadopago", "B"), payment);
        var json = body.GetProperty("items")[0];
        Assert.Equal(new[] { "amount", "currency", "periodStart", "provider", "reference", "status" },
            json.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

        var cursor = Uri.EscapeDataString(first.NextCursor!);
        var remaining = (await owner.GetFromJsonAsync<PaymentHistoryPageDto>($"{Route}?cursor={cursor}"))!;
        Assert.Equal(new[] { "A", "C" }, remaining.Items.Select(item => item.Reference));
        Assert.Null(remaining.NextCursor);

        using var foreignCursor = await other.GetAsync($"{Route}?userId={ownerId}&cursor={cursor}");
        using var wrongFilter = await owner.GetAsync($"{Route}?status=refunded&cursor={cursor}");
        Assert.Equal(HttpStatusCode.BadRequest, foreignCursor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongFilter.StatusCode);
        var admin = (await other.GetFromJsonAsync<PaymentHistoryPageDto>($"{Route}?userId={ownerId}"))!;
        Assert.Equal("D", Assert.Single(admin.Items).Reference);

        var filtered = (await owner.GetFromJsonAsync<PaymentHistoryPageDto>($"{Route}?status=refunded&from=2026-09-15&to=2026-09-15"))!;
        Assert.Equal("B", Assert.Single(filtered.Items).Reference);
        var empty = (await owner.GetFromJsonAsync<PaymentHistoryPageDto>($"{Route}?to=2026-08-14"))!;
        Assert.Empty(empty.Items);
    }

    [Theory]
    [InlineData("status=pending")]
    [InlineData("limit=0")]
    [InlineData("limit=51")]
    [InlineData("cursor=bad")]
    [InlineData("from=bad")]
    [InlineData("from=2026-09-16&to=2026-09-15")]
    public async Task InvalidFiltersReturnBadRequest(string query)
    {
        using var context = new GamesApiTestContext();
        using var owner = await context.AuthenticatedClientAsync();
        using var response = await owner.GetAsync($"{Route}?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static PaymentRecord Payment(long subscriptionId, string provider, string reference, string status,
        decimal amount, string currency, DateTime start)
        => new()
        {
            SubscriptionId = subscriptionId, Provider = provider, ExternalPaymentId = reference,
            ExternalInvoiceId = $"invoice-{reference}", Status = status, Amount = amount, Currency = currency,
            PeriodStart = start, PeriodEnd = start.AddMonths(1), ApprovedAt = status == "rejected" ? null : start,
        };
}
