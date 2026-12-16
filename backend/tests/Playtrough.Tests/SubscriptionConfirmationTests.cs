using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Notifications;
using Playtrough.Api.Dtos.Subscriptions;
using Playtrough.Api.Events;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Implementations;
using Playtrough.Api.Subscriptions;
using Xunit;

namespace Playtrough.Tests;

public sealed class SubscriptionConfirmationTests
{
    private const string Route = "/api/webhooks/mercadopago";
    private const string Secret = "test-webhook-secret";
    private const string External = "agreement123";
    private const string Authorization = "subscription_preapproval";
    private const string InvoiceTopic = "subscription_authorized_payment";
    internal const string MySqlTestConnection = "PLAYTROUGHT_CONFIRMATION_TEST_MYSQL";

    [Fact]
    public async Task SignedReceiptIsDurableAndDeduplicatedBeforeAnyProviderCall()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock);
        using var client = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var invalid = await Send(client, clock.UtcNow, 1, Authorization, External, secret: "wrong");
        using var old = await Send(client, clock.UtcNow.AddMinutes(-6), 2, Authorization, External);
        using var changed = await Send(client, clock.UtcNow, 3, Authorization, External, bodyResource: "unrelated");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Empty(await db.PaymentWebhookReceipts.ToArrayAsync());

        var repeats = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Send(client, clock.UtcNow, 4, Authorization, External)));
        foreach (var response in repeats)
        {
            using (response) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Single(await db.PaymentWebhookReceipts.ToArrayAsync());
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(PaymentWebhookReceived)).ToArrayAsync());
        Assert.Equal(0, gateway.AgreementReads);
    }

    [Fact]
    public async Task SignedSimulationUsesTheBodyTopicWhenTheUrlTopicDiffers()
    {
        var clock = Clock();
        using var context = Context(new ConfirmationGateway(), clock);
        using var client = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var response = await Send(client, clock.UtcNow, 123456, Authorization, "123456", queryTopic: "subscriptions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var receipt = Assert.Single(await db.PaymentWebhookReceipts.ToArrayAsync());
        Assert.Equal(Authorization, receipt.Topic);
        Assert.Equal("123456", receipt.ResourceId);
    }

    [Fact]
    public Task OnlyApprovedMatchingPaymentsActivateAndLateInvoicesCannotExtendTheRenewalTwice()
        => VerifyConfirmationAsync((gateway, clock) => Context(gateway, clock));

    [SubscriptionConfirmationMySqlFact]
    public async Task MySqlProcessesConfirmedRenewalsAndDeduplicatesPaymentsAndNotices()
    {
        var connection = await PrepareMySqlAsync("");
        await VerifyConfirmationAsync((gateway, clock) => Context(gateway, clock, services => ConfigureMySql(services, connection)));
    }

    [SubscriptionConfirmationMySqlFact]
    public async Task MySqlCancellationInFlightPreservesAnApprovedConcurrentRenewal()
    {
        var connection = await PrepareMySqlAsync("_cancel_race");
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock, services => ConfigureMySql(services, connection));
        using var subscriber = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var confirmation = scope.ServiceProvider.GetRequiredService<PaymentConfirmation>();
        await SetUpAsync(db, gateway);
        var subscriptionId = await db.UserSubscriptions.Select(item => item.Id).SingleAsync();
        var boundary = clock.UtcNow.AddDays(3);
        gateway.AddInvoice(100, 300, boundary.AddMonths(-1));
        gateway.AddInvoice(101, 301, boundary);
        await confirmation.RecordAsync(subscriptionId, gateway.Agreement, gateway.Invoices[100], gateway.Payments[300], default);
        clock.UtcNow = boundary;

        var providerReceivedCancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.BeforeCancelAsync = async ct =>
        {
            providerReceivedCancellation.SetResult();
            await releaseCancellation.Task.WaitAsync(ct);
        };
        gateway.OnCancel = () => gateway.Agreement = gateway.Agreement with { Status = "canceled", Version = 3 };

        var request = subscriber.PostAsync("/api/subscriptions/me/cancel", null);
        try
        {
            await providerReceivedCancellation.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await confirmation.RecordAsync(subscriptionId, gateway.Agreement, gateway.Invoices[101], gateway.Payments[301], default);
        }
        finally
        {
            releaseCancellation.TrySetResult();
        }

        using var cancellation = await request;
        Assert.Equal(HttpStatusCode.OK, cancellation.StatusCode);
        using var repeated = await subscriber.PostAsync("/api/subscriptions/me/cancel", null);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        await confirmation.RecordAsync(subscriptionId, gateway.Agreement, gateway.Invoices[101], gateway.Payments[301], default);

        var account = await Account(subscriber);
        Assert.Equal("canceled", account.Status);
        Assert.Equal("premium", account.EffectivePlan);
        Assert.Equal(boundary.AddMonths(1).UtcDateTime, account.AccessEndsAt);
        Assert.Null(account.NextRenewalAt);
        Assert.Equal(1, gateway.CancelCalls);
        Assert.Equal(2, await db.PaymentRecords.CountAsync());
        Assert.Single(await db.SubscriptionStateHistory.Where(item => item.Reason == "cancellation").ToArrayAsync());
    }

    [SubscriptionConfirmationMySqlFact]
    public async Task MySqlLateRenewalRacingGraceExpirationRestoresPremiumOnce()
    {
        var connection = await PrepareMySqlAsync("_grace_race");
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock, services =>
        {
            ConfigureMySql(services, connection);
            services.PostConfigure<SubscriptionCheckoutOptions>(options => options.GraceDays = 2);
        });
        using var subscriber = await context.AuthenticatedClientAsync();
        await using var billingScope = context.Factory.Services.CreateAsyncScope();
        await using var expirationScope = context.Factory.Services.CreateAsyncScope();
        await using var lockScope = context.Factory.Services.CreateAsyncScope();
        var db = billingScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var confirmation = billingScope.ServiceProvider.GetRequiredService<PaymentConfirmation>();
        var expiration = expirationScope.ServiceProvider.GetRequiredService<SubscriptionExpiration>();
        var lockDb = lockScope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        var subscriptionId = await db.UserSubscriptions.Select(item => item.Id).SingleAsync();
        var boundary = clock.UtcNow.AddDays(3);
        gateway.AddInvoice(100, 300, boundary.AddMonths(-1));
        gateway.AddInvoice(101, 301, boundary);
        await confirmation.RecordAsync(subscriptionId, gateway.Agreement, gateway.Invoices[100], gateway.Payments[300], default);
        clock.UtcNow = boundary;
        var rejected = gateway.Payments[301] with { Status = "rejected", DateApproved = null };
        await confirmation.RecordAsync(subscriptionId, gateway.Agreement, gateway.Invoices[101], rejected, default);
        var duringGrace = await Account(subscriber);
        Assert.Equal("pastDue", duringGrace.Status);
        Assert.Equal("premium", duringGrace.EffectivePlan);
        Assert.Equal(boundary.AddDays(2).UtcDateTime, duringGrace.AccessEndsAt);

        clock.UtcNow = boundary.AddDays(2);
        var paid = gateway.Payments[301] with { Id = 302, DateApproved = clock.UtcNow };
        var retry = gateway.Invoices[101] with { PaymentId = paid.Id };
        await using (var held = await SubscriptionTransactions.BeginAsync(lockDb, default))
        {
            await lockDb.UserSubscriptions.Where(item => item.Id == subscriptionId)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status));
            var expiring = expiration.ExpireDueAsync(default);
            var renewing = confirmation.RecordAsync(subscriptionId, gateway.Agreement, retry, paid, default);
            Assert.False(renewing.IsCompleted);
            await held.CommitAsync();
            await Task.WhenAll(expiring, renewing).WaitAsync(TimeSpan.FromSeconds(20));
        }
        await confirmation.RecordAsync(subscriptionId, gateway.Agreement, retry, paid, default);

        var restored = await Account(subscriber);
        Assert.Equal("active", restored.Status);
        Assert.Equal("premium", restored.EffectivePlan);
        Assert.Equal(boundary.AddMonths(1).UtcDateTime, restored.AccessEndsAt);
        Assert.Equal(3, await db.PaymentRecords.CountAsync());
        Assert.Null(await db.UserSubscriptions.Select(item => item.GraceUntil).SingleAsync());
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(PaymentFailed)).ToArrayAsync());
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(SubscriptionActivated)).ToArrayAsync());
    }

    internal static async Task<string> PrepareMySqlAsync(string databaseSuffix)
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(MySqlTestConnection));
        if (connection.Server is not ("127.0.0.1" or "localhost")
            || !connection.Database.StartsWith("playtrought_confirmation_test_", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a dedicated local MySQL schema named playtrought_confirmation_test_*.");
        connection.Database += databaseSuffix;
        await using var schema = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseMySQL(connection.ConnectionString).Options);
        await schema.Database.EnsureCreatedAsync();
        return connection.ConnectionString;
    }

    internal static void ConfigureMySql(IServiceCollection services, string connection)
    {
        services.RemoveAll<AppDbContext>();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
        services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection));
    }

    private static async Task VerifyConfirmationAsync(Func<ConfirmationGateway, TimeProvider, GamesApiTestContext> makeContext)
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = makeContext(gateway, clock);
        using var author = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync();
        using var provider = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
        await SetUpAsync(db, gateway);

        await Deliver(1, Authorization, External);
        var awaiting = await Account(author);
        Assert.Equal("pending", awaiting.Status);
        Assert.Equal("free", awaiting.EffectivePlan);
        Assert.Empty(await db.PaymentRecords.ToArrayAsync());

        var current = clock.UtcNow.AddDays(-3);
        gateway.AddInvoice(101, 301, current);
        gateway.Payments[301] = gateway.Payments[301] with { PayerId = 999 };
        await Deliver(2, InvoiceTopic, "101");
        Assert.Empty(await db.PaymentRecords.ToArrayAsync());
        Assert.Equal("free", (await Account(author)).EffectivePlan);

        gateway.Payments[301] = gateway.Payments[301] with { PayerId = 42, Price = 1 };
        await Deliver(3, "payment", "301");
        Assert.Empty(await db.PaymentRecords.ToArrayAsync());

        gateway.Payments[301] = gateway.Payments[301] with { Price = 8500m, Status = "pending" };
        await Deliver(4, InvoiceTopic, "101");
        Assert.Empty(await db.PaymentRecords.ToArrayAsync());
        gateway.Payments[301] = gateway.Payments[301] with { Status = "approved" };
        await Deliver(5, "payment", "301");
        var activated = await Account(author);
        Assert.Equal("active", activated.Status);
        Assert.Equal("premium", activated.EffectivePlan);
        Assert.Equal(current.AddMonths(1).UtcDateTime, activated.AccessEndsAt);

        // A first invoice arrives late, after the renewal already granted access for the correct dates.
        gateway.AddInvoice(100, 300, current.AddMonths(-1));
        await Deliver(6, InvoiceTopic, "100");
        await Deliver(7, InvoiceTopic, "101");
        await Deliver(7, InvoiceTopic, "101");
        await outbox.ProcessBatchAsync(default);
        Assert.Equal(current.AddMonths(1).UtcDateTime, (await Account(author)).AccessEndsAt);
        Assert.Equal(2, await db.PaymentRecords.CountAsync());
        Assert.Single(await db.SubscriptionStateHistory.ToArrayAsync());
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(SubscriptionActivated)).ToArrayAsync());
        Assert.Single((await author.GetFromJsonAsync<NotificationPageDto>("/api/notifications"))!.Items,
            item => item.Destination == "/subscription");
        Assert.Empty((await other.GetFromJsonAsync<NotificationPageDto>("/api/notifications"))!.Items);

        var history = (await author.GetFromJsonAsync<PaymentHistoryPageDto>("/api/payments/me?status=approved&limit=1"))!;
        Assert.Equal("301", Assert.Single(history.Items).Reference);
        var cursor = Uri.EscapeDataString(history.NextCursor!);
        var next = (await author.GetFromJsonAsync<PaymentHistoryPageDto>($"/api/payments/me?status=approved&cursor={cursor}"))!;
        Assert.Equal("300", Assert.Single(next.Items).Reference);
        Assert.Empty((await other.GetFromJsonAsync<PaymentHistoryPageDto>("/api/payments/me"))!.Items);

        async Task Deliver(int id, string topic, string resource)
        {
            using var response = await Send(provider, clock.UtcNow, id, topic, resource);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await outbox.ProcessBatchAsync(default);
        }
    }

    [Fact]
    public async Task SignedWebhookActivatesPremiumWhilePeriodicConfirmationIsPaused()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        var deadline = clock.UtcNow.AddHours(1);
        using var context = Context(gateway, clock, services =>
            services.PostConfigure<SubscriptionCheckoutOptions>(options => options.PausePeriodicConfirmationUntil = deadline));
        using var author = await context.AuthenticatedClientAsync();
        using var provider = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        gateway.AddInvoice(101, 301, clock.UtcNow);
        var reconciliation = scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>();

        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal("free", (await Account(author)).EffectivePlan);
        Assert.Equal(0, gateway.AgreementReads);

        using var response = await Send(provider, clock.UtcNow, 1, InvoiceTopic, "101");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(default);
        Assert.Equal("premium", (await Account(author)).EffectivePlan);
        Assert.Equal(1, gateway.AgreementReads);

        clock.UtcNow = deadline;
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal(2, gateway.AgreementReads);
        Assert.Single(await db.PaymentRecords.ToArrayAsync());
    }

    [Fact]
    public async Task RecentPendingCheckoutCanConfirmOnTheNextShortIntervalWithoutAWebhook()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock);
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway, clock.UtcNow.UtcDateTime);
        var reconciliation = scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>();
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal("free", (await Account(author)).EffectivePlan);

        clock.UtcNow = clock.UtcNow.AddSeconds(14);
        gateway.AddInvoice(101, 301, clock.UtcNow);
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal(1, gateway.AgreementReads);

        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal("premium", (await Account(author)).EffectivePlan);
        Assert.Equal(2, gateway.AgreementReads);
        Assert.Single(await db.PaymentRecords.ToArrayAsync());
    }

    [Fact]
    public async Task PeriodicReconciliationRecoversAMissingWebhookAndWaitsForAnEarlyPaidPeriod()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock);
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        var start = clock.UtcNow.AddMinutes(4);
        gateway.AddInvoice(101, 301, start, clock.UtcNow);
        var reconciliation = scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>();
        await reconciliation.ReconcileDueAsync(default);
        Assert.Single(await db.PaymentRecords.ToArrayAsync());
        Assert.Equal("free", (await Account(author)).EffectivePlan);
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal(1, gateway.AgreementReads);

        clock.UtcNow = clock.UtcNow.AddMinutes(5);
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal(2, gateway.AgreementReads);
        var subscription = await db.UserSubscriptions.AsNoTracking().SingleAsync();
        Assert.Equal(UserSubscriptionStatus.Active, subscription.Status);
        Assert.Equal(start.AddMonths(1).UtcDateTime, subscription.PaidThrough);
        Assert.Single(await db.PaymentRecords.ToArrayAsync());
    }

    [Fact]
    public async Task ReconciliationAcceptsAnApprovedPaymentOnlyAfterTheSandboxAccountsMatch()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock);
        using var author = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        gateway.AddInvoice(101, 301, clock.UtcNow);
        gateway.Payments[301] = gateway.Payments[301] with { LiveMode = true };
        var reconciliation = scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>();

        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal("free", (await Account(author)).EffectivePlan);
        Assert.Empty(await db.PaymentRecords.ToArrayAsync());

        gateway.Payments[301] = gateway.Payments[301] with { MatchesSandboxAccounts = true };
        clock.UtcNow = clock.UtcNow.AddMinutes(5);
        await reconciliation.ReconcileDueAsync(default);
        Assert.Equal("premium", (await Account(author)).EffectivePlan);
        Assert.Single(await db.PaymentRecords.ToArrayAsync());
    }

    [Theory]
    [InlineData(42, 99, true)]
    [InlineData(43, 99, false)]
    [InlineData(42, 100, false)]
    public async Task AdapterSupportsTheHostedSandboxPaymentResponse(int buyerId, int sellerId, bool matches)
    {
        using var http = new HttpClient(new Transport(sellerId));
        var gateway = new MercadoPagoSubscriptionGateway(http, Options.Create(new SubscriptionCheckoutOptions
            { Enabled = true, AccessToken = "APP_USR-fixture", SandboxBuyerId = buyerId }));

        var agreement = await gateway.GetAgreementAsync(External, default);
        var invoice = Assert.Single(await gateway.FindInvoicesAsync(agreement.Id, null, default));
        var payment = await gateway.GetPaymentAsync(invoice.PaymentId!.Value, default);

        Assert.True(agreement.Version < 0);
        Assert.True(payment.LiveMode);
        Assert.Equal(matches, payment.MatchesSandboxAccounts);
    }

    [Fact]
    public async Task AdapterReadsTheCanonicalSubscriptionInvoiceAndPaymentIndependently()
    {
        using var http = new HttpClient(new Transport());
        var gateway = new MercadoPagoSubscriptionGateway(http, Options.Create(new SubscriptionCheckoutOptions { Enabled = true, AccessToken = "TEST-fixture" }));
        var agreement = await gateway.GetAgreementAsync(External, default);
        var invoice = await gateway.GetInvoiceAsync(101, default);
        var payment = await gateway.GetPaymentAsync(301, default);
        Assert.Equal(agreement.Id, invoice.AgreementId);
        Assert.Equal(agreement.Reference, invoice.Reference);
        Assert.Equal(agreement.PayerId, payment.PayerId);
        Assert.Equal(8500m, payment.Price);
        Assert.Equal("approved", payment.Status);
        Assert.Equal("cancelled", (await gateway.CancelAsync(External, default)).Status);
    }

    [Fact]
    public async Task CancellationWaitsForConfirmationRecoversALostResponseAndExpiresOnce()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock);
        using var customer = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync();
        using var anonymous = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        var start = clock.UtcNow.AddDays(-3);
        gateway.AddInvoice(101, 301, start);
        await scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>().ReconcileDueAsync(default);
        const string cancel = "/api/subscriptions/me/cancel";
        using var unauthenticated = await anonymous.PostAsync(cancel, null);
        using var unrelated = await other.PostAsync(cancel, null);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
        Assert.True((await Account(customer)).CanCancel);

        gateway.OnCancel = () => throw new SubscriptionGatewayException(rejected: true);
        using var rejected = await customer.PostAsync(cancel, null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        Assert.Equal("rejected", (await Account(customer)).CancellationStatus);

        gateway.OnCancel = () =>
        {
            gateway.Agreement = gateway.Agreement with { Status = "canceled", Version = 3 };
            throw new SubscriptionGatewayException();
        };
        using var uncertain = await customer.PostAsync(cancel, null);
        using var repeated = await customer.PostAsync(cancel, null);
        Assert.Equal(HttpStatusCode.Accepted, uncertain.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        var pending = await Account(customer);
        Assert.Equal("pending", pending.CancellationStatus);
        Assert.Equal("active", pending.Status);
        Assert.NotNull(pending.NextRenewalAt);
        Assert.Equal(2, gateway.CancelCalls);

        clock.UtcNow = clock.UtcNow.AddSeconds(31);
        await scope.ServiceProvider.GetRequiredService<SubscriptionCancellation>().ReconcileDueAsync(default);
        using var confirmed = await customer.PostAsync(cancel, null);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var canceled = await Account(customer);
        Assert.Equal("confirmed", canceled.CancellationStatus);
        Assert.Equal("canceled", canceled.Status);
        Assert.Equal("premium", canceled.EffectivePlan);
        Assert.Equal(pending.AccessEndsAt, canceled.AccessEndsAt);
        Assert.Null(canceled.NextRenewalAt);
        Assert.Equal(2, gateway.CancelCalls);
        Assert.Single(await db.SubscriptionStateHistory.Where(item => item.Reason == "cancellation").ToArrayAsync());

        clock.UtcNow = start.AddMonths(1);
        var expiration = scope.ServiceProvider.GetRequiredService<SubscriptionExpiration>();
        await expiration.ExpireDueAsync(default);
        await expiration.ExpireDueAsync(default);
        var expired = await db.UserSubscriptions.AsNoTracking().SingleAsync();
        Assert.Equal(UserSubscriptionStatus.Expired, expired.Status);
        Assert.Null(expired.CheckoutOwnerId);
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(SubscriptionExpired)).ToArrayAsync());
    }

    [Fact]
    public async Task AccountClosureSchedulesCancellationAndQueuesAnEmailAfterConfirmation()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var app = Context(gateway, clock);
        using var customer = await app.AuthenticatedClientAsync();
        await using var scope = app.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        gateway.AddInvoice(101, 301, clock.UtcNow.AddDays(-3));
        await scope.ServiceProvider.GetRequiredService<SubscriptionReconciliation>().ReconcileDueAsync(default);

        using var closure = await customer.PostAsJsonAsync("/api/users/me/close", new { password = LoginApiFactory.Password });
        Assert.True(closure.IsSuccessStatusCode, await closure.Content.ReadAsStringAsync());
        Assert.Contains("\"premiumCancellationPending\":true", await closure.Content.ReadAsStringAsync());
        var subscription = await db.UserSubscriptions.AsNoTracking().SingleAsync();
        Assert.Equal(SubscriptionCancellationStatus.Pending, subscription.CancellationStatus);
        Assert.Equal("", await db.SubscriptionOperations.Select(item => item.PayerEmail).SingleAsync());
        var closed = await db.Users.AsNoTracking().SingleAsync(user => user.Id == subscription.UserId);
        Assert.Null(closed.Email);
        Assert.NotNull(closed.ClosureContact);
        Assert.DoesNotContain("games_user_1@example.com", closed.ClosureContact);
        Assert.True(await db.PaymentRecords.AnyAsync());

        gateway.OnCancel = () => gateway.Agreement = gateway.Agreement with { Status = "canceled", Version = 3 };
        var cancellation = scope.ServiceProvider.GetRequiredService<SubscriptionCancellation>();
        await cancellation.ReconcileDueAsync(default);
        await cancellation.ReconcileDueAsync(default);
        Assert.Equal(1, gateway.CancelCalls);
        Assert.Equal(SubscriptionCancellationStatus.Confirmed,
            await db.UserSubscriptions.Select(item => item.CancellationStatus).SingleAsync());
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(AccountClosurePremiumCanceled)).ToArrayAsync());
    }

    [Fact]
    public async Task RejectionGrantsGraceOnlyAfterPaidCoverageAndAnotherAttemptMaySucceed()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock,
            services => services.PostConfigure<SubscriptionCheckoutOptions>(options => options.GraceDays = 2));
        using var customer = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        var confirmation = scope.ServiceProvider.GetRequiredService<PaymentConfirmation>();
        var expiration = scope.ServiceProvider.GetRequiredService<SubscriptionExpiration>();
        var id = await db.UserSubscriptions.Select(item => item.Id).SingleAsync();
        var start = clock.UtcNow.AddDays(-3);
        var boundary = start.AddMonths(1);
        gateway.AddInvoice(101, 301, start);
        var first = gateway.Payments[301] with { Status = "rejected", DateApproved = null };
        await confirmation.RecordAsync(id, gateway.Agreement, gateway.Invoices[101], first, default);
        var unpaid = await Account(customer);
        Assert.Equal("pastDue", unpaid.Status);
        Assert.Equal("free", unpaid.EffectivePlan);
        Assert.Null(unpaid.AccessEndsAt);

        var retry = gateway.Payments[301] with { Id = 302 };
        await confirmation.RecordAsync(id, gateway.Agreement, gateway.Invoices[101] with { PaymentId = 302 }, retry, default);
        Assert.Equal("premium", (await Account(customer)).EffectivePlan);
        clock.UtcNow = boundary;
        gateway.AddInvoice(102, 303, boundary);
        var rejected = gateway.Payments[303] with { Status = "rejected", DateApproved = null };
        for (var attempt = 0; attempt < 2; attempt++)
            await confirmation.RecordAsync(id, gateway.Agreement, gateway.Invoices[102], rejected, default);
        var grace = await db.UserSubscriptions.AsNoTracking().SingleAsync();
        Assert.Equal(UserSubscriptionStatus.PastDue, grace.Status);
        Assert.Equal(boundary.UtcDateTime, grace.PaidThrough);
        Assert.Equal(boundary.AddDays(2).UtcDateTime, grace.GraceUntil);
        Assert.Equal(3, await db.PaymentRecords.CountAsync());
        Assert.Equal(2, await db.OutboxMessages.CountAsync(item => item.Type == nameof(PaymentFailed)));

        clock.UtcNow = boundary.AddDays(2).AddMilliseconds(-1);
        await expiration.ExpireDueAsync(default);
        Assert.Equal(UserSubscriptionStatus.PastDue, await db.UserSubscriptions.Select(item => item.Status).SingleAsync());
        clock.UtcNow = boundary.AddDays(2);
        await expiration.ExpireDueAsync(default);
        Assert.Equal(UserSubscriptionStatus.Expired, await db.UserSubscriptions.Select(item => item.Status).SingleAsync());
    }

    [Fact]
    public async Task OnlyAFullReversalOfCurrentCoverageRevokesAccessAndAnOldApprovalCannotRestoreIt()
    {
        var clock = Clock();
        var gateway = new ConfirmationGateway();
        using var context = Context(gateway, clock);
        using var customer = await context.AuthenticatedClientAsync();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetUpAsync(db, gateway);
        var confirmation = scope.ServiceProvider.GetRequiredService<PaymentConfirmation>();
        var id = await db.UserSubscriptions.Select(item => item.Id).SingleAsync();
        var start = clock.UtcNow.AddDays(-3);
        gateway.AddInvoice(100, 300, start.AddMonths(-1));
        gateway.AddInvoice(101, 301, start);
        await Record(100, gateway.Payments[300]);
        await Record(101, gateway.Payments[301]);
        await Record(100, gateway.Payments[300] with { Status = "charged_back", LastUpdated = clock.UtcNow });
        await Record(101, gateway.Payments[301] with { RefundedAmount = 100, LastUpdated = clock.UtcNow });
        await Record(101, gateway.Payments[301] with { RefundedAmount = 100, LastUpdated = clock.UtcNow });
        Assert.Equal("premium", (await Account(customer)).EffectivePlan);

        await Record(101, gateway.Payments[301] with { RefundedAmount = 8500, LastUpdated = clock.UtcNow.AddSeconds(1) });
        await Record(101, gateway.Payments[301]);
        Assert.Equal("free", (await Account(customer)).EffectivePlan);
        Assert.Null(await db.UserSubscriptions.Select(item => item.PaidThrough).SingleAsync());
        Assert.Single(await db.SubscriptionStateHistory.Where(item => item.Reason == "payment_reversal").ToArrayAsync());
        Assert.Single(await db.OutboxMessages.Where(item => item.Type == nameof(SubscriptionExpired)).ToArrayAsync());
        Assert.Equal(new[] { 8500m, 100m, 8400m },
            await db.SubscriptionPaymentRefunds.OrderBy(item => item.Id).Select(item => item.Amount).ToArrayAsync());

        Task Record(long invoice, ProviderPayment payment)
            => confirmation.RecordAsync(id, gateway.Agreement, gateway.Invoices[invoice], payment, default);
    }

    private static async Task SetUpAsync(AppDbContext db, ConfirmationGateway gateway, DateTime createdAt = default)
    {
        var userId = await db.Users.Where(item => item.UserName == "games_user_1").Select(item => item.Id).SingleAsync();
        var plan = new SubscriptionPlan { Code = SubscriptionPlanCode.Premium, Version = 2, Price = 8500m, Currency = "ARS",
            Interval = SubscriptionInterval.Month, IsActive = true };
        var operation = new SubscriptionOperation
        {
            UserId = userId, PayerEmail = "buyer@example.test", IdempotencyKey = Guid.NewGuid(), Status = SubscriptionOperationStatus.Ready,
            CreatedAt = createdAt,
            Subscription = new UserSubscription { UserId = userId, CheckoutOwnerId = userId, Provider = "mercadopago", Plan = plan,
                ExternalSubscriptionId = External },
        };
        db.SubscriptionOperations.Add(operation);
        await db.SaveChangesAsync();
        gateway.Agreement = new(External, operation.Id.ToString("N"), "authorized", 2, 42, 8500m, "ARS", DateTimeOffset.UtcNow.AddDays(27));
    }

    private static async Task<AccountSubscriptionDto> Account(HttpClient client)
        => (await client.GetFromJsonAsync<AccountSubscriptionDto>("/api/subscriptions/me"))!;

    private static async Task<HttpResponseMessage> Send(HttpClient client, DateTimeOffset now, int eventId, string topic,
        string resource, string secret = Secret, string? bodyResource = null, string? queryTopic = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Route}?data.id={resource}&type={queryTopic ?? topic}");
        var ts = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string requestId = "sample-notification-request";
        var json = new { id = eventId, type = topic, live_mode = false, data = new { id = bodyResource ?? resource } };
        var digest = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"id:{resource};request-id:{requestId};ts:{ts};"));
        request.Headers.Add("x-request-id", requestId);
        request.Headers.Add("x-signature", $"ts={ts},v1={Convert.ToHexString(digest)}");
        request.Content = JsonContent.Create(json);
        return await client.SendAsync(request);
    }

    private static CatalogPersistenceClock Clock()
        => new() { UtcNow = new DateTimeOffset(DateTimeOffset.UtcNow.UtcTicks / 10 * 10, TimeSpan.Zero) };

    private static GamesApiTestContext Context(ConfirmationGateway gateway, TimeProvider clock, Action<IServiceCollection>? configure = null) =>
        new(concurrent: true, clock: clock, runOutboxWorker: false, configure: services =>
        {
            services.PostConfigure<SubscriptionCheckoutOptions>(options =>
            {
                options.Enabled = true;
                options.AccessToken = "TEST-fixture";
                options.WebhookSecret = Secret;
                options.ReturnUrl = "http://localhost:4200/subscription";
            });
            services.RemoveAll<ISubscriptionConfirmationGateway>();
            services.AddSingleton<ISubscriptionConfirmationGateway>(gateway);
            services.RemoveAll<ISubscriptionCancellationGateway>();
            services.AddSingleton<ISubscriptionCancellationGateway>(gateway);
            configure?.Invoke(services);
        });

    private sealed class ConfirmationGateway : ISubscriptionConfirmationGateway, ISubscriptionCancellationGateway
    {
        internal ProviderAgreement Agreement { get; set; } = null!;
        internal int AgreementReads { get; private set; }
        internal int CancelCalls { get; private set; }
        internal Func<ProviderAgreement>? OnCancel { get; set; }
        internal Func<CancellationToken, Task>? BeforeCancelAsync { get; set; }
        internal Dictionary<long, ProviderInvoice> Invoices { get; } = [];
        internal Dictionary<long, ProviderPayment> Payments { get; } = [];

        internal void AddInvoice(long id, long payment, DateTimeOffset date, DateTimeOffset? approvedAt = null)
        {
            Invoices.Add(id, new(id, External, Agreement.Reference, 8500m, "ARS", date, payment));
            Payments.Add(payment, new(payment, 42, "approved", 8500m, "ARS", approvedAt ?? date, false));
        }

        public Task<ProviderAgreement> GetAgreementAsync(string id, CancellationToken ct)
        {
            Assert.Equal(External, id);
            AgreementReads++;
            return Task.FromResult(Agreement);
        }

        public Task<ProviderInvoice> GetInvoiceAsync(long id, CancellationToken ct) => Task.FromResult(Invoices[id]);
        public async Task<ProviderAgreement> CancelAsync(string id, CancellationToken ct)
        {
            Assert.Equal(External, id);
            CancelCalls++;
            if (BeforeCancelAsync is not null) await BeforeCancelAsync(ct);
            return OnCancel!();
        }

        public Task<ProviderPayment> GetPaymentAsync(long id, CancellationToken ct) => Task.FromResult(Payments[id]);
        public Task<IReadOnlyList<ProviderInvoice>> FindInvoicesAsync(string? agreementId, long? paymentId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ProviderInvoice>>(Invoices.Values
                .Where(item => (agreementId is null || item.AgreementId == agreementId) && (paymentId is null || item.PaymentId == paymentId))
                .ToArray());
    }

    private sealed class Transport(int? sandboxCollectorId = null) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var json = request.RequestUri!.AbsolutePath switch
            {
                "/users/me" => """{"id":99,"tags":["test_user"]}""",
                "/preapproval/agreement123" when sandboxCollectorId.HasValue => """
                    {"id":"agreement123","external_reference":"reference","status":"authorized","payer_id":42,
                     "last_modified":"2026-11-25T09:00:00-03:00",
                     "auto_recurring":{"frequency":1,"frequency_type":"months","transaction_amount":"8500","currency_id":"ARS"}}
                    """,
                "/preapproval/agreement123" => """
                    {"id":"agreement123","external_reference":"reference","version":2,"status":"authorized","payer_id":42,
                     "auto_recurring":{"frequency":1,"frequency_type":"months","transaction_amount":"8500","currency_id":"ARS"}}
                    """,
                "/authorized_payments/101" => """
                    {"id":101,"preapproval_id":"agreement123","external_reference":"reference","transaction_amount":8500,
                     "currency_id":"ARS","debit_date":"2026-11-25T09:00:00-03:00","payment":{"id":301}}
                    """,
                "/authorized_payments/search" when request.RequestUri.Query.Contains("limit=10", StringComparison.Ordinal) => """
                    {"paging":{"offset":0,"total":1},"results":[{"id":101,"preapproval_id":"agreement123",
                     "external_reference":"reference","transaction_amount":8500,"currency_id":"ARS",
                     "debit_date":"2026-11-25T09:00:00-03:00","payment":{"id":301}}]}
                    """,
                "/v1/payments/301" when sandboxCollectorId.HasValue => $$"""
                    {"id":301,"payer":{"id":"42"},"collector_id":{{sandboxCollectorId}},"transaction_amount":8500,
                     "currency_id":"ARS","status":"approved","date_approved":"2026-11-25T09:05:00-03:00","live_mode":true}
                    """,
                "/v1/payments/301" => """
                    {"id":301,"payer":{"id":"42"},"transaction_amount":8500,"currency_id":"ARS","status":"approved",
                     "date_approved":"2026-11-25T09:05:00-03:00","live_mode":false}
                    """,
                _ => throw new InvalidOperationException(),
            };
            if (request.Method == HttpMethod.Put)
            {
                Assert.Equal("/preapproval/agreement123", request.RequestUri.AbsolutePath);
                Assert.Equal("""{"status":"cancelled"}""", await request.Content!.ReadAsStringAsync(ct));
                json = json.Replace("authorized", "cancelled", StringComparison.Ordinal);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}

public sealed class SubscriptionConfirmationMySqlFactAttribute : FactAttribute
{
    public SubscriptionConfirmationMySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SubscriptionConfirmationTests.MySqlTestConnection)))
            Skip = "Requires a dedicated local confirmation MySQL schema.";
    }
}
