using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Moderation;

internal sealed class TextModerationOptions
{
    internal const string SectionName = "TextModeration";

    public bool Enabled { get; set; }
    public string Model { get; set; } = "omni-moderation-latest";
    public string ApiKey { get; set; } = string.Empty;
    [Range(1, 2000)] public int MaxInputCharacters { get; set; } = 2000;
    [Range(1, 30)] public int TimeoutSeconds { get; set; } = 8;
    [Range(1, 600)] public int RequestsPerMinute { get; set; } = 30;

    internal static bool IsModelIdentifier(string? value) => value is { Length: > 0 and <= 128 }
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':');

    internal bool HasCredential() => ApiKey.Length is > 0 and <= 512 && ApiKey.All(character => character is >= '!' and <= '~');
}
