using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Models;
using Playtrough.Api.Subscriptions;
using Xunit;

namespace Playtrough.Tests;

public sealed class SubscriptionCheckoutTests
{
    private const string Route = "/api/subscriptions";
    internal const string MySqlTestConnection = "PLAYTROUGHT_CHECKOUT_TEST_MYSQL";
    private const string Link = "https://www.mercadopago.com.ar/subscriptions/checkout?preapproval_id=fixture123";
    private static readonly ProviderSubscription Ready = new("fixture123", "pending", Link);

    [Fact]
    public async Task ClosedOrAlteredRequestsNeverReserveAnOperation()
    {
        using var disabled = new GamesApiTestContext();
        using var visitor = await disabled.AuthenticatedClientAsync();
        using var forbidden = await Start(visitor, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, forbidden.StatusCode);

        var gateway = new Gateway();
        using var context = Enabled(gateway);
        using var user = await context.AuthenticatedClientAsync();
        using var guest = context.Factory.CreateClient();
        using var unauthenticated = await Start(guest, Guid.NewGuid());
        using var stale = await Start(user, Guid.NewGuid(), version: 99);
        using var tampered = await user.PostAsJsonAsync(Route, new { planVersion = 2, idempotencyKey = Guid.NewGuid(), price = 1 });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        Assert.Equal(0, gateway.Creates);
    }

    [Fact]
    public Task ConcurrentRequestsShareOneCheckoutAndOnlyTheServerSuppliesThePrice()
        => VerifyConcurrentRequestsAsync(gateway => Enabled(gateway));

    [SubscriptionCheckoutMySqlFact]
    public async Task MySqlConcurrentRequestsShareOneCheckout()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_checkout_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL schema named playtrought_checkout_test_*.");
        await using var schema = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options);
        await schema.Database.EnsureCreatedAsync();
        await VerifyConcurrentRequestsAsync(gateway => Enabled(gateway, configure: services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection.ConnectionString));
        }));
    }

    private static async Task VerifyConcurrentRequestsAsync(Func<Gateway, GamesApiTestContext> makeContext)
    {
        var started = new TaskCompletionSource<SubscriptionCheckoutTerms>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource<ProviderSubscription>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateway = new Gateway
        {
            OnCreate = (terms, ct) =>
            {
                started.TrySetResult(terms);
                return ready.Task.WaitAsync(ct);
            },
        };
        using var context = makeContext(gateway);
        using var user = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await PublishOffer(db);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var key = Guid.NewGuid();
        var duplicate = Guid.NewGuid();
        var first = Start(user, key, ct: deadline.Token);
        var second = Start(user, duplicate, ct: deadline.Token);
        try
        {
            var terms = await started.Task.WaitAsync(deadline.Token);
            Assert.Equal(8500m, terms.Price);
            Assert.Equal("ARS", terms.Currency);
            Assert.Equal("games_user_1@example.com", terms.PayerEmail);
            Assert.NotEqual(key.ToString("N"), terms.Reference);
            Assert.Equal(1, await db.SubscriptionOperations.CountAsync(deadline.Token));
            var during = await Task.WhenAny(first, second).WaitAsync(deadline.Token);
            Assert.Equal(HttpStatusCode.Accepted, (await during).StatusCode);
        }
        finally { ready.TrySetResult(Ready); }
        using var firstResponse = await first;
        using var secondResponse = await second;
        var response = Assert.Single(new[] { firstResponse, secondResponse }, item => item.StatusCode == HttpStatusCode.OK);
        Assert.Equal(Link, (await response.Content.ReadFromJsonAsync<SubscriptionCheckoutDto>())!.CheckoutUrl);
        using var replay = await Start(user, key);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(1, gateway.Creates);
        Assert.Equal(1, await db.UserSubscriptions.CountAsync());
        var account = (await user.GetFromJsonAsync<AccountSubscriptionDto>(Route + "/me?status=authorized"))!;
        Assert.Equal("pending", account.Status);
        Assert.Equal("free", account.EffectivePlan);
        Assert.True(account.CanResumeCheckout);
    }

    [Fact]
    public async Task LostResponseReconcilesTheOriginalReferenceEvenWhenAnEarlierSearchIsEmpty()
    {
        var clock = new CatalogPersistenceClock { UtcNow = DateTimeOffset.UtcNow };
        string? reference = null;
        var gateway = new Gateway
        {
            OnCreate = (terms, _) =>
            {
                reference = terms.Reference;
                throw new SubscriptionGatewayException();
            },
        };
        using var context = Enabled(gateway, clock);
        using var user = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await PublishOffer(db);
        var key = Guid.NewGuid();
        using var initial = await Start(user, key);
        using var tooSoon = await Start(user, key);
        Assert.Equal(HttpStatusCode.Accepted, initial.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, tooSoon.StatusCode);
        Assert.Equal(0, gateway.Searches);
        clock.UtcNow = clock.UtcNow.AddSeconds(6);
        using var missing = await Start(user, key);
        Assert.Equal(HttpStatusCode.Accepted, missing.StatusCode);

        gateway.OnFind = (terms, _) =>
        {
            Assert.Equal(reference, terms.Reference);
            return Task.FromResult<ProviderSubscription?>(Ready);
        };
        clock.UtcNow = clock.UtcNow.AddSeconds(6);
        using var recovered = await Start(user, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.Equal(Link, (await recovered.Content.ReadFromJsonAsync<SubscriptionCheckoutDto>())!.CheckoutUrl);
        Assert.Equal(1, gateway.Creates);
        Assert.Equal(2, gateway.Searches);
        var item = await db.UserSubscriptions.AsNoTracking().SingleAsync();
        Assert.Equal("fixture123", item.ExternalSubscriptionId);
        Assert.Equal(UserSubscriptionStatus.Pending, item.Status);
    }

    [Fact]
    public async Task SandboxCheckoutStoresTheTestBuyerEmailWithoutChangingTheAccountEmail()
    {
        const string buyer = "test_user_123@testuser.com";
        var gateway = new Gateway
        {
            OnCreate = (terms, _) =>
            {
                Assert.Equal(buyer, terms.PayerEmail);
                return Task.FromResult(Ready);
            },
        };
        using var context = Enabled(gateway, configure: services =>
            services.PostConfigure<SubscriptionCheckoutOptions>(options => options.SandboxBuyerEmail = buyer));
        using var user = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await PublishOffer(db);

        using var response = await Start(user, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var operation = await db.SubscriptionOperations.AsNoTracking().SingleAsync();
        Assert.Equal(buyer, operation.PayerEmail);
        Assert.Equal("games_user_1@example.com", await db.Users.Where(item => item.Id == operation.UserId)
            .Select(item => item.Email).SingleAsync());
    }

    [Fact]
    public async Task DefinitiveRejectionKeepsTheOldKeyRejectedAndFreesTheCheckoutSlot()
    {
        var gateway = new Gateway { OnCreate = (_, _) => throw new SubscriptionGatewayException(rejected: true) };
        using var context = Enabled(gateway);
        using var user = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await PublishOffer(db);
        var key = Guid.NewGuid();
        using var rejected = await Start(user, key);
        using var replay = await Start(user, key);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.Null(await db.UserSubscriptions.Select(item => item.CheckoutOwnerId).SingleAsync());
        gateway.OnCreate = (_, _) => Task.FromResult(Ready);
        using var attemptedAgain = await Start(user, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, attemptedAgain.StatusCode);
        Assert.Equal(2, gateway.Creates);
    }

    [Fact]
    public async Task GatewayUsesPendingHostedCheckoutAndValidatesTheReturnedOffer()
    {
        var terms = new SubscriptionCheckoutTerms("myreference", "buyer@example.test", 8500m, "ARS");
        var expectedPrice = "8500";
        var handler = new Transport(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.mercadopago.com/preapproval", request.RequestUri!.AbsoluteUri);
            Assert.Contains("stage", request.Headers.GetValues("X-scope"));
            var body = await request.Content!.ReadAsStringAsync(ct);
            Assert.Contains("\"status\":\"pending\"", body);
            Assert.Contains("\"transaction_amount\":" + expectedPrice, body);
            return Json("""
                {"id":"fixture123","external_reference":"myreference","status":"pending",
                 "init_point":"https://www.mercadopago.com.ar/subscriptions/checkout?preapproval_id=fixture123",
                 "auto_recurring":{"frequency":1,"frequency_type":"months","transaction_amount":"8500.00","currency_id":"ARS"}}
                """);
        });
        using var http = new HttpClient(handler);
        var gateway = new MercadoPagoSubscriptionGateway(http, Options.Create(Settings()));
        Assert.Equal(Ready, await gateway.CreateAsync(terms, default));
        expectedPrice = "10";
        await Assert.ThrowsAsync<SubscriptionGatewayException>(() => gateway.CreateAsync(terms with { Price = 10 }, default));
    }

    [Fact]
    public async Task SearchUsesPayerEmailAndOnlyAcceptsTheExactReference()
    {
        var handler = new Transport((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("buyer@example.test", QueryHelpers.ParseQuery(request.RequestUri!.Query)["payer_email"].ToString());
            return Task.FromResult(Json("""
                {"paging":{"offset":0,"total":2},"results":[{"external_reference":"unrelated"},
                  {"id":"fixture123","external_reference":"myreference","status":"authorized",
                   "auto_recurring":{"frequency":1,"frequency_type":"months","transaction_amount":8500,"currency_id":"ARS"}}]}
                """));
        });
        using var http = new HttpClient(handler);
        var gateway = new MercadoPagoSubscriptionGateway(http, Options.Create(Settings()));
        var terms = new SubscriptionCheckoutTerms("myreference", "buyer@example.test", 8500m, "ARS");
        Assert.Equal(new ProviderSubscription("fixture123", "authorized", null), await gateway.FindAsync(terms, default));
        Assert.Null(await gateway.FindAsync(terms with { Reference = "absent" }, default));
    }

    [Theory]
    [InlineData("{\"id\":42,\"tags\":[\"test_user\"]}", true)]
    [InlineData("{\"id\":42,\"tags\":[\"normal\"]}", false)]
    [InlineData("{\"id\":42}", false)]
    [InlineData("{\"tags\":[\"test_user\"]}", false)]
    public async Task AppUserCredentialRequiresAProviderVerifiedTestSellerBeforeCheckout(string seller, bool allowed)
    {
        var settings = Settings();
        settings.AccessToken = "APP_USR-fixture";
        var checkoutRequests = 0;
        var searches = 0;
        var verifications = 0;
        var handler = new Transport((request, _) =>
        {
            Assert.Equal(settings.AccessToken, request.Headers.Authorization?.Parameter);
            if (request.RequestUri!.AbsolutePath == "/users/me")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.False(request.Headers.Contains("X-scope"));
                verifications++;
                return Task.FromResult(Json(seller));
            }

            if (request.RequestUri.AbsolutePath == "/preapproval/search")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.False(request.Headers.Contains("X-scope"));
                searches++;
                return Task.FromResult(Json("""{"paging":{"offset":0,"total":0},"results":[]}"""));
            }

            checkoutRequests++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/preapproval", request.RequestUri.AbsolutePath);
            Assert.False(request.Headers.Contains("X-scope"));
            return Task.FromResult(Json("""
                {"id":"fixture123","external_reference":"myreference","status":"pending",
                 "init_point":"https://www.mercadopago.com.ar/subscriptions/checkout?preapproval_id=fixture123",
                 "auto_recurring":{"frequency":1,"frequency_type":"months","transaction_amount":8500,"currency_id":"ARS"}}
                """));
        });
        using var http = new HttpClient(handler);
        var gateway = new MercadoPagoSubscriptionGateway(http, Options.Create(settings));
        var terms = new SubscriptionCheckoutTerms("myreference", "buyer@example.test", 8500m, "ARS");
        if (allowed)
        {
            Assert.Null(await gateway.FindAsync(terms, default));
            Assert.Equal(Ready, await gateway.CreateAsync(terms, default));
        }
        else await Assert.ThrowsAsync<SubscriptionGatewayException>(() => gateway.CreateAsync(terms, default));
        Assert.Equal(1, verifications);
        Assert.Equal(allowed ? 1 : 0, checkoutRequests);
        Assert.Equal(allowed ? 1 : 0, searches);
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    private static Task<HttpResponseMessage> Start(HttpClient client, Guid key, int version = 2, CancellationToken ct = default)
        => client.PostAsJsonAsync(Route, new StartSubscriptionCheckout(version, key), ct);

    private static SubscriptionCheckoutOptions Settings() => new() { Enabled = true, AccessToken = "TEST-fixture", ReturnUrl = "http://localhost:4200/subscription" };

    private static GamesApiTestContext Enabled(Gateway gateway, TimeProvider? clock = null, Action<IServiceCollection>? configure = null) =>
        new(concurrent: true, clock: clock, configure: services =>
        {
            services.PostConfigure<SubscriptionCheckoutOptions>(options =>
            {
                options.Enabled = true;
                options.AccessToken = Settings().AccessToken;
                options.ReturnUrl = Settings().ReturnUrl;
            });
            services.RemoveAll<ISubscriptionPaymentGateway>();
            services.AddSingleton<ISubscriptionPaymentGateway>(gateway);
            configure?.Invoke(services);
        });

    private static async Task PublishOffer(AppDbContext db)
    {
        db.SubscriptionPlans.Add(new SubscriptionPlan
        {
            Code = SubscriptionPlanCode.Premium, Version = 2, Price = 8500m, Currency = "ARS",
            Interval = SubscriptionInterval.Month, IsActive = true,
        });
        await db.SaveChangesAsync();
    }

    private sealed class Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }

    private sealed class Gateway : ISubscriptionPaymentGateway
    {
        internal int Creates;
        internal int Searches;
        internal Func<SubscriptionCheckoutTerms, CancellationToken, Task<ProviderSubscription>> OnCreate { get; set; } = (_, _) => Task.FromResult(Ready);
        internal Func<SubscriptionCheckoutTerms, CancellationToken, Task<ProviderSubscription?>> OnFind { get; set; } = (_, _) => Task.FromResult<ProviderSubscription?>(null);

        public Task<ProviderSubscription> CreateAsync(SubscriptionCheckoutTerms terms, CancellationToken ct)
        {
            Interlocked.Increment(ref Creates);
            return OnCreate(terms, ct);
        }

        public Task<ProviderSubscription?> FindAsync(SubscriptionCheckoutTerms terms, CancellationToken ct)
        {
            Interlocked.Increment(ref Searches);
            return OnFind(terms, ct);
        }
    }
}

public sealed class SubscriptionCheckoutMySqlFactAttribute : FactAttribute
{
    public SubscriptionCheckoutMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SubscriptionCheckoutTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local checkout MySQL schema.";
    }
}
