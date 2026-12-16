using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Interfaces;
using Playtrough.Api.Repositories.Interfaces;
using Playtrough.Api.Repositories.Implementations;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Catalog;

public static class ConfigureGameCatalog
{
    public static IServiceCollection AddGameCatalog(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddSingleton<IValidateOptions<GameBrainOptions>, GameBrainOptionsValidator>();
        services.AddOptions<GameBrainOptions>().BindSafely(configuration.GetSection(GameBrainOptions.SectionName))
            .Configure(settings => settings.ApiKey = PrivateConfiguration.ReadSecret(configuration, "GameBrain:ApiKey"))
            .ValidateOnStart();
        services.AddOptions<CatalogSettings>().BindSafely(configuration.GetSection(CatalogSettings.SectionName))
            .Validate(settings => !settings.UseFake || environment.IsDevelopment(),
                "Catalog:UseFake can only be true in Development.")
            .Validate(settings => settings.RefreshAfterDays is >= 1 and <= 3650,
                "Catalog:RefreshAfterDays must be between 1 and 3650.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddSingleton<GameBrainGate>();
        services.AddHostedService<GameMetadataCleanup>();
        services.AddSingleton<GameCoverRefresh>();
        services.AddHostedService(provider => provider.GetRequiredService<GameCoverRefresh>());
        services.AddSingleton<GameCatalogCache>();
        services.AddScoped<IGameRepository, GameRepository>();
        services.AddScoped<GameService>();
        services.AddScoped<IGameService>(provider => provider.GetRequiredService<GameService>());
        services.AddHttpClient<GameBrainClient>((provider, client) =>
        {
            var settings = provider.GetRequiredService<IOptions<GameBrainOptions>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl.TrimEnd('/') + "/");
            // Each attempt includes body reading; queue/backoff are separate.
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            // Do not forward the credential to a redirect target.
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        .RemoveAllLoggers();
        services.AddSingleton<DisabledGameCatalogProvider>();
        if (environment.IsDevelopment()) services.AddSingleton<FakeGameCatalogProvider>();
        services.AddTransient<IGameDataProvider>(provider =>
        {
            var catalog = provider.GetRequiredService<IOptions<CatalogSettings>>().Value;
            if (catalog.UseFake) return provider.GetRequiredService<FakeGameCatalogProvider>();
            return provider.GetRequiredService<IOptions<GameBrainOptions>>().Value.Enabled
                ? provider.GetRequiredService<GameBrainClient>()
                : provider.GetRequiredService<DisabledGameCatalogProvider>();
        });
        return services;
    }
}
