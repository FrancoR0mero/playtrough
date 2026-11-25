namespace Playtrough.Api.Moderation;

internal interface ITextModerationProvider
{
    Task<TextModerationResult> AnalyzeAsync(string text, CancellationToken ct = default, string? model = null);
}

internal sealed record ModerationSignal(bool Flagged, double Score);

internal sealed record TextModerationResult(string Model, bool Flagged, IReadOnlyDictionary<string, ModerationSignal> Categories);

internal enum TextModerationFailure { Disabled, InvalidInput, RateLimited, Timeout, Temporary, Rejected, InvalidResponse }

internal sealed class TextModerationException(TextModerationFailure failure, TimeSpan? retryAfter = null)
    : Exception($"Text moderation failed ({failure}).")
{
    public TextModerationFailure Failure { get; } = failure;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
