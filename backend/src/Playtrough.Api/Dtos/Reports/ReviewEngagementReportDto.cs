namespace Playtrough.Api.Dtos.Reports;

public sealed record ReviewEngagementTotals(int Reviews, long Likes, long Dislikes, long Comments);
public sealed record ReviewEngagementRow(int ReviewId, int GameId, string Game, string Username, DateTime PublishedAt,
    long? EntryId, int Likes, int Dislikes, int Comments)
{
    public string? CoverUrl { get; init; }
}
public sealed record ReviewEngagementReportDto(DateOnly? From, DateOnly? To, ReviewEngagementTotals Totals,
    IReadOnlyList<ReviewEngagementRow> ByLikes, IReadOnlyList<ReviewEngagementRow> ByDislikes,
    IReadOnlyList<ReviewEngagementRow> ByComments);
