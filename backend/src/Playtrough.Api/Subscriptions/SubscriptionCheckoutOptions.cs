using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

public sealed class SubscriptionCheckoutOptions
{
    internal const string SectionName = "SubscriptionCheckout";
    public bool Enabled { get; set; }
    public string AccessToken { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
    [Range(1, 20)] public int TimeoutSeconds { get; set; } = 10;

    internal bool HasTestToken()
        => AccessToken.Length is > 5 and <= 512 && AccessToken.StartsWith("TEST-", StringComparison.Ordinal)
            && AccessToken.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    internal bool HasValidReturnUrl()
        => Uri.TryCreate(ReturnUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)
            && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/subscription" && uri.Query.Length == 0 && uri.Fragment.Length == 0;
}

internal static class ConfigureSubscriptionCheckout
{
    internal static IServiceCollection AddSubscriptionCheckout(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        const string section = SubscriptionCheckoutOptions.SectionName;
        services.AddOptions<SubscriptionCheckoutOptions>().BindSafely(configuration.GetSection(section))
            .Configure(options => options.AccessToken = PrivateConfiguration.ReadSecret(configuration, $"{section}:AccessToken"))
            .ValidateDataAnnotations()
            .Validate(options => !options.Enabled || (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
                && options.HasTestToken() && options.HasValidReturnUrl(),
                "Subscription checkout requires a sandbox server, a test access token and a valid return URL.")
            .ValidateOnStart();
        services.AddScoped<SubscriptionCheckout>();
        services.AddHttpClient<ISubscriptionPaymentGateway, MercadoPagoSubscriptionGateway>((services, client) =>
        {
            client.Timeout = TimeSpan.FromSeconds(services.GetRequiredService<IOptions<SubscriptionCheckoutOptions>>().Value.TimeoutSeconds);
            client.MaxResponseContentBufferSize = 256 * 1024;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        return services;
    }
}
