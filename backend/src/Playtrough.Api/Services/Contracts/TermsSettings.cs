using System.Text.RegularExpressions;

namespace Playtrough.Api.Services.Contracts;

public sealed class TermsSettings
{
    public string? Version { get; set; }
    public string? EffectiveOn { get; set; }
    public string? Responsible { get; set; }
    public string? Contact { get; set; }
    public TermsSection[] Terms { get; set; } = [];
    public TermsSection[] Privacy { get; set; } = [];

    public static bool IsValid(TermsSettings settings) => settings.Version is null
        || (Regex.IsMatch(settings.Version, @"\A[a-z0-9._-]{1,64}\z")
            && DateOnly.TryParseExact(settings.EffectiveOn, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)
            && !string.IsNullOrWhiteSpace(settings.Responsible) && !string.IsNullOrWhiteSpace(settings.Contact)
            && ValidSections(settings.Terms) && ValidSections(settings.Privacy));

    private static bool ValidSections(TermsSection[] sections) => sections.Length > 0
        && sections.All(section => !string.IsNullOrWhiteSpace(section.Title)
            && section.Paragraphs.Length > 0 && section.Paragraphs.All(item => !string.IsNullOrWhiteSpace(item)));
}

public sealed class TermsSection
{
    public string Title { get; init; } = "";
    public string[] Paragraphs { get; init; } = [];
}
