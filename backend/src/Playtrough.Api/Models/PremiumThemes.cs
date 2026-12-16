namespace Playtrough.Api.Models;

internal static class PremiumThemes
{
    internal const string Classic = "classic";
    private const string Nebula = "nebula";
    private const string Glacial = "glacial";
    private const string Solar = "solar";

    internal const string Pattern = @"\A(?:" + Classic + "|" + Nebula + "|" + Glacial + "|" + Solar + @")\z";
    internal static IReadOnlyList<string> Options { get; } = [Classic, Nebula, Glacial, Solar];

    internal static string? ToStorage(string theme) => theme == Classic ? null : theme;
}
