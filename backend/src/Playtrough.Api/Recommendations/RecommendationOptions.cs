using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Recommendations;

public sealed class RecommendationOptions
{
    internal const string SectionName = "Recommendations";
    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gemini-3.1-flash-lite";
    [StringLength(1_000)] public string AdditionalInstructions { get; set; } = "";
    [Range(1, 60)] public int TimeoutSeconds { get; set; } = 15;
    [Range(1024, 65536)] public int MaxContextBytes { get; set; } = 16384;
    [Range(128, 4096)] public int MaxOutputTokens { get; set; } = 1024;
    [Range(1, 120)] public int RequestsPerMinute { get; set; } = 10;
    [Range(1, 30)] public int MaxFailedAttemptsPerDay { get; set; } = 5;

    internal bool HasValidModel() => Model.Length is >= 8 and <= 80
        && Model.StartsWith("gemini-", StringComparison.Ordinal)
        && Model.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.');

    internal bool HasCredential() => ApiKey.Length is >= 16 and <= 512
        && ApiKey.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
