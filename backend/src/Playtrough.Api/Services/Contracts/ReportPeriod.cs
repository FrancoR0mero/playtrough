using Playtrough.Api.Dtos.Reports;

namespace Playtrough.Api.Services.Contracts;

internal static class ReportPeriod
{
    internal static (DateOnly From, DateOnly To)? Resolve(ActivityReportQuery query, TimeProvider clock)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var minimum = new DateOnly(1970, 1, 1);
        var to = query.To ?? today;
        if (to < minimum || to > today) return null;
        var from = query.From ?? DateOnly.FromDayNumber(Math.Max(minimum.DayNumber, to.DayNumber - 89));
        return from >= minimum && to >= from && to.DayNumber - from.DayNumber < 366 ? (from, to) : null;
    }
}
