namespace Playtrough.Api.Dtos.Reports;

public sealed class ActivityReportQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}

public sealed record ActivityReportMonth(DateOnly Month, int LibraryChanges, int ReviewsPublished);

public sealed record ActivityReportDto(DateOnly From, DateOnly To, int ActiveDays, int EndingStreak, int LongestStreak,
    IReadOnlyList<ActivityReportMonth> Months);

public sealed record ActivityComparisonPeriod(DateOnly From, DateOnly To, int ActiveDays, int EndingStreak, int LongestStreak,
    int LibraryChanges, int ReviewsPublished);

public sealed record ActivityComparisonDto(ActivityComparisonPeriod Current, ActivityComparisonPeriod Previous,
    DateTime AccessEndsAt, DateTime CheckedAt);
