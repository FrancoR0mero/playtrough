using Playtrough.Api.Dtos.Reports;

namespace Playtrough.Api.Services.Contracts;

internal static class ReportPeriod
{
    internal static readonly DateOnly Earliest = new(1970, 1, 1);

    internal static (DateOnly From, DateOnly To)? Resolve(ActivityReportQuery query, TimeProvider clock)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var to = query.To ?? today;
        if (to < Earliest || to > today) return null;
        var from = query.From ?? DateOnly.FromDayNumber(Math.Max(Earliest.DayNumber, to.DayNumber - 89));
        return from >= Earliest && to >= from && to.DayNumber - from.DayNumber < 366 ? (from, to) : null;
    }
}
