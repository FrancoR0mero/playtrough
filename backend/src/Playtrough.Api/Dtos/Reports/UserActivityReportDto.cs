namespace Playtrough.Api.Dtos.Reports;

public sealed record UserActivityReportMonth(DateOnly Month, int Registrations, int ActiveUsers);

public sealed record UserActivityReportDto(DateOnly From, DateOnly To, int Registrations, int ActiveUsers,
    IReadOnlyList<UserActivityReportMonth> Months);
