namespace Playtrough.Api.Dtos.Reports;

public sealed record ModerationMetricsReportDto(
    DateOnly From, DateOnly To, int TotalCases, IReadOnlyList<ModerationStatusCount> ByStatus,
    int CasesWithFirstClosure, double? AverageResolutionHours, int AiAssistedCases,
    int ReviewedAutomaticHides, int ReversedAutomaticHides);

public sealed record ModerationStatusCount(string Status, int Count);
