using System.Threading.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Playtrough.Api.Models;

namespace Playtrough.Api.Recommendations;

internal static class ConfigureRecommendations
{
    internal static IServiceCollection AddRecommendations(this IServiceCollection services, IConfiguration configuration)
    {
        const string section = RecommendationOptions.SectionName;
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<RecommendationOptions>().BindSafely(configuration.GetSection(section))
            .Configure(options => options.ApiKey = PrivateConfiguration.ReadSecret(configuration, $"{section}:ApiKey"))
            .ValidateDataAnnotations()
            .Validate(options => options.HasValidModel(), "Recommendations:Model is invalid.")
            .Validate(options => !options.Enabled || options.HasCredential(), "Recommendations:ApiKey requires a valid server secret when enabled.")
            .ValidateOnStart();
        services.AddSingleton<RecommendationProviderBudget>();
        services.AddScoped<RecommendationContextBuilder>();
        services.AddScoped<RecommendationGenerationService>();
        services.AddScoped<RecommendationQuota>();
        services.AddScoped(services => new RecommendationRequests(services.GetRequiredService<RecommendationQuota>(),
            services.GetRequiredService<RecommendationGenerationService>(), services.GetRequiredService<ILogger<RecommendationRequests>>()));
        services.AddHttpClient<IRecommendationProvider, GeminiRecommendationProvider>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        return services;
    }
}

internal sealed class RecommendationProviderBudget(IOptions<RecommendationOptions> options) : IDisposable
{
    private readonly FixedWindowRateLimiter limiter = new(new FixedWindowRateLimiterOptions
    {
        PermitLimit = options.Value.RequestsPerMinute,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    });

    internal void Acquire()
    {
        using var lease = limiter.AttemptAcquire();
        if (!lease.IsAcquired) throw new RecommendationProviderException(RecommendationFailure.RateLimited);
    }

    public void Dispose() => limiter.Dispose();
}
