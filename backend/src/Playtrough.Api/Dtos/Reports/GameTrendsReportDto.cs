namespace Playtrough.Api.Dtos.Reports;

public sealed record GameTrendRow(int GameId, string Game, int CurrentAdds, int PreviousAdds);

public sealed record GameTrendsReportDto(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo,
    IReadOnlyList<GameTrendRow> Games);
