using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Dtos.Reports;

public sealed class LibraryReportQuery
{
    [RegularExpression("^(playing|backlog|beaten|completed|abandoned)$")]
    public string? Status { get; init; }

    [Range(1000, 9999)]
    public int? FromYear { get; init; }

    [Range(1000, 9999)]
    public int? ToYear { get; init; }
}

public sealed record LibraryReportStatus(string Status, int Count);
public sealed record LibraryReportYear(int Year, int Count);
public sealed record LibraryReportRating(decimal Rating, int Count);
public sealed record LibraryReportGenre(string Genre, int Count);

public sealed record LibraryReportDto(int TotalGames, IReadOnlyList<LibraryReportStatus> ByStatus,
    IReadOnlyList<LibraryReportYear> ByReleaseYear, IReadOnlyList<LibraryReportRating> ByRating,
    IReadOnlyList<LibraryReportGenre> ByGenre, int WithoutReleaseYear, int WithoutRating, int WithoutGenre);
