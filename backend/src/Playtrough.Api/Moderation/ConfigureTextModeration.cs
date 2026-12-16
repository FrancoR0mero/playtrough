using System.Threading.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Playtrough.Api.Models;

namespace Playtrough.Api.Moderation;

internal static class ConfigureTextModeration
{
    internal static IServiceCollection AddTextModeration(this IServiceCollection services, IConfiguration configuration)
    {
        const string section = TextModerationOptions.SectionName;
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<TextModerationOptions>()
            .BindSafely(configuration.GetSection(section))
            .Configure(options => options.ApiKey = PrivateConfiguration.ReadSecret(configuration, $"{section}:ApiKey"))
            .ValidateDataAnnotations()
            .Validate(options => TextModerationOptions.IsModelIdentifier(options.Model), "TextModeration:Model is invalid.")
            .Validate(options => !options.Enabled || options.HasCredential(), "TextModeration:ApiKey requires a valid server secret when enabled.")
            .ValidateOnStart();

        services.AddSingleton<TextModerationBudget>();
        services.AddScoped<TextModerationJobs>();
        services.AddScoped<TextModerationProcessor>();
        services.AddScoped<TextModerationApplication>();
        services.AddScoped<TextModerationOperations>();
        services.AddScoped<TextModerationPolicies>();
        services.AddHttpClient<ITextModerationProvider, OpenAiModerationProvider>(client =>
            client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            })
            .RemoveAllLoggers();
        return services;
    }
}

internal sealed class TextModerationBudget(IOptions<TextModerationOptions> options) : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly FixedWindowRateLimiter limiter = new(new FixedWindowRateLimiterOptions
    {
        PermitLimit = options.Value.RequestsPerMinute,
        Window = Window,
        QueueLimit = 0,
        AutoReplenishment = true,
    });

    internal void Acquire()
    {
        using var lease = limiter.AttemptAcquire();
        if (!lease.IsAcquired)
            throw new TextModerationException(TextModerationFailure.RateLimited,
                lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? retry : Window);
    }

    public void Dispose() => limiter.Dispose();
}
