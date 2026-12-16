namespace Playtrough.Api.Dtos.Reports;

public sealed record LibraryBacklogItem(string Game, DateOnly AddedOn, int DaysWaiting);
public sealed record LibraryProgressReportDto(DateOnly From, DateOnly To, DateOnly BacklogAsOf,
    int AddedGames, int BacklogCount,
    IReadOnlyList<LibraryReportStatus> AddedByStatus, IReadOnlyList<LibraryBacklogItem> OldestBacklog);

public sealed record PremiumFunnelReportDto(DateOnly From, DateOnly To, DateTime AsOf, int CheckoutsStarted,
    int CheckoutsReady, int FirstPayments, int EligibleForRenewal, int Renewed,
    int RejectedRenewalPeriods, int RecoveredRenewalPeriods);

public sealed record RecommendationUsefulnessMonth(DateOnly Month, int Generations, int Suggested, int Helpful,
    int Unhelpful, int Unrated);
public sealed record RecommendationUsefulnessReportDto(DateOnly From, DateOnly To, int Generations, int Suggested,
    int Helpful, int Unhelpful, int Unrated, IReadOnlyList<RecommendationUsefulnessMonth> Months);
