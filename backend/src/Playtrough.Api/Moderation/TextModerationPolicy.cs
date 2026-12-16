using System.Text.Json;
using Playtrough.Api.Models;

namespace Playtrough.Api.Moderation;

internal static class TextModerationPolicy
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal sealed record CategoryThreshold(decimal? ReviewAt, decimal? HideAt);

    internal static Dictionary<string, CategoryThreshold?> ReadRules(string rulesJson)
    {
        var rules = JsonSerializer.Deserialize<Dictionary<string, CategoryThreshold?>>(rulesJson, Json)
            ?? throw new InvalidOperationException("Invalid text moderation policy rules.");
        if (rules.Any(item => !IsValid(item.Value)))
            throw new InvalidOperationException("Invalid text moderation policy thresholds.");
        return rules;
    }

    internal static string WriteRules(IReadOnlyDictionary<string, CategoryThreshold> rules)
        => JsonSerializer.Serialize(rules, Json);

    internal static (ModerationRecommendation Recommendation, string? HideCategory) Evaluate(
        ModerationPolicyVersion policy, TextModerationResult result)
    {
        var rules = ReadRules(policy.RulesJson);

        var recommendation = policy.FlaggedForReview && result.Flagged ? ModerationRecommendation.Review : ModerationRecommendation.Allow;
        foreach (var (category, signal) in result.Categories)
        {
            if (!rules.TryGetValue(category, out var value) || value is null) continue;
            if (value.HideAt is { } hide && signal.Score >= (double)hide)
            {
                if (policy.AutomaticHideEnabled) return (ModerationRecommendation.Hide, category);
                recommendation = ModerationRecommendation.Review;
            }
            if (value.ReviewAt is { } review && signal.Score >= (double)review)
                recommendation = ModerationRecommendation.Review;
        }
        return (recommendation, null);
    }

    internal static bool IsValid(CategoryThreshold? value) => value is not null
        && (value.ReviewAt.HasValue || value.HideAt.HasValue)
        && value.ReviewAt is not (< 0 or > 1) && value.HideAt is not (< 0 or > 1)
        && (!value.ReviewAt.HasValue || !value.HideAt.HasValue || value.ReviewAt <= value.HideAt);
}
