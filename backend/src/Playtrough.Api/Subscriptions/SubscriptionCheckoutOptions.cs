using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

public sealed class SubscriptionCheckoutOptions
{
    internal const string SectionName = "SubscriptionCheckout";
    public bool Enabled { get; set; }
    public string AccessToken { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
    public string SandboxBuyerEmail { get; set; } = "";
    public long SandboxBuyerId { get; set; }
    public DateTimeOffset? PausePeriodicConfirmationUntil { get; set; }
    [Range(1, 20)] public int TimeoutSeconds { get; set; } = 10;
    [Range(0, 30)] public int GraceDays { get; set; }

    internal bool RequiresSandboxSellerVerification => AccessToken.StartsWith("APP_USR-", StringComparison.Ordinal);

    internal bool HasSandboxCredentialFormat()
        => AccessToken.Length <= 512 && (AccessToken.Length > 5 && AccessToken.StartsWith("TEST-", StringComparison.Ordinal)
            || AccessToken.Length > 8 && RequiresSandboxSellerVerification)
            && AccessToken.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    internal bool HasValidReturnUrl()
        => Uri.TryCreate(ReturnUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)
            && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/subscription" && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    internal bool HasValidSandboxBuyerEmail()
        => MailAddress.TryCreate(SandboxBuyerEmail, out var email)
            && email.Address == SandboxBuyerEmail
            && email.Host.Equals("testuser.com", StringComparison.OrdinalIgnoreCase);
}

internal static class ConfigureSubscriptionCheckout
{
    internal static IServiceCollection AddSubscriptionCheckout(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        const string section = SubscriptionCheckoutOptions.SectionName;
        services.AddOptions<SubscriptionCheckoutOptions>().BindSafely(configuration.GetSection(section))
            .Configure(options =>
            {
                options.AccessToken = PrivateConfiguration.ReadSecret(configuration, $"{section}:AccessToken");
                options.WebhookSecret = PrivateConfiguration.ReadSecret(configuration, $"{section}:WebhookSecret");
                options.SandboxBuyerEmail = environment.IsDevelopment()
                    ? PrivateConfiguration.ReadSecret(configuration, $"{section}:SandboxBuyerEmail")
                    : "";
                options.SandboxBuyerId = environment.IsDevelopment()
                    && long.TryParse(PrivateConfiguration.ReadSecret(configuration, $"{section}:SandboxBuyerId"), out var buyerId)
                    ? buyerId : 0;
                options.PausePeriodicConfirmationUntil = environment.IsDevelopment()
                    && DateTimeOffset.TryParseExact(PrivateConfiguration.ReadSecret(configuration, $"{section}:PausePeriodicConfirmationUntil"),
                        "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var deadline)
                    ? deadline : null;
            })
            .ValidateDataAnnotations()
            .Validate(options => !options.Enabled || (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
                && options.HasSandboxCredentialFormat() && options.HasValidReturnUrl(),
                "Subscription checkout requires a sandbox server, a test access token and a valid return URL.")
            .Validate(options => options.SandboxBuyerEmail.Length == 0 || options.HasValidSandboxBuyerEmail(),
                "The sandbox buyer email must be a Mercado Pago test account at testuser.com.")
            .ValidateOnStart();
        services.AddScoped<SubscriptionCheckout>();
        services.AddScoped<MercadoPagoWebhooks>();
        services.AddScoped<SubscriptionReconciliation>();
        services.AddScoped<PaymentConfirmation>();
        services.AddScoped<SubscriptionCancellation>();
        services.AddScoped<SubscriptionExpiration>();
        services.AddScoped<ISubscriptionPaymentGateway>(services => services.GetRequiredService<MercadoPagoSubscriptionGateway>());
        services.AddScoped<ISubscriptionConfirmationGateway>(services => services.GetRequiredService<MercadoPagoSubscriptionGateway>());
        services.AddScoped<ISubscriptionCancellationGateway>(services => services.GetRequiredService<MercadoPagoSubscriptionGateway>());
        services.AddScoped<Playtrough.Api.Events.IOutboxHandler, PaymentWebhookHandler>();
        if (!environment.IsEnvironment("Testing")) services.AddHostedService<SubscriptionReconciliationWorker>();
        services.AddHttpClient<MercadoPagoSubscriptionGateway>((services, client) =>
        {
            client.Timeout = TimeSpan.FromSeconds(services.GetRequiredService<IOptions<SubscriptionCheckoutOptions>>().Value.TimeoutSeconds);
            client.MaxResponseContentBufferSize = 256 * 1024;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        return services;
    }
}
