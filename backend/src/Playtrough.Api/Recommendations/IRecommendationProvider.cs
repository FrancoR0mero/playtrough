using System.Text.Json;

namespace Playtrough.Api.Recommendations;

internal interface IRecommendationProvider
{
    Task<RecommendationResult> GenerateAsync(JsonElement context, CancellationToken ct = default);
}

internal sealed record RecommendationSuggestion(int GameId, string Reason);

internal sealed record RecommendationResult(string Model, IReadOnlyList<RecommendationSuggestion> Items);

internal enum RecommendationFailure { Disabled, InvalidInput, InvalidResponse, RateLimited, Timeout, Temporary, Rejected }

internal sealed class RecommendationProviderException(RecommendationFailure failure)
    : Exception($"Recommendation provider failure: {failure}.")
{
    internal RecommendationFailure Failure { get; } = failure;
}
