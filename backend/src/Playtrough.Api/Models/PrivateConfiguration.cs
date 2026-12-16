using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;

namespace Playtrough.Api.Models;

internal static class PrivateConfiguration
{
    internal static string ReadSecret(IConfiguration configuration, string key)
    {
        // Accept secrets only from environment variables and the standard user-secrets provider.
        if (configuration is IConfigurationRoot root)
            foreach (var provider in root.Providers.Reverse())
            {
                var privateSource = provider is EnvironmentVariablesConfigurationProvider ||
                    provider is JsonConfigurationProvider json &&
                    string.Equals(Path.GetFileName(json.Source.Path), "secrets.json", StringComparison.OrdinalIgnoreCase);
                if (privateSource && provider.TryGet(key, out var value)) return value ?? string.Empty;
            }
        return string.Empty;
    }
}
