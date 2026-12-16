namespace Playtrough.Api.Dtos.Reports;

public sealed record SubscriptionMetricsReportDto(
    DateOnly From, DateOnly To, DateTime AsOf, int ActiveSubscriptions,
    int Activations, int AccessLosses, IReadOnlyList<SubscriptionCurrencyTotals> ByCurrency);

public sealed record SubscriptionCurrencyTotals(
    string Currency, decimal Gross, decimal Refunds, decimal EstimatedRevenue);
