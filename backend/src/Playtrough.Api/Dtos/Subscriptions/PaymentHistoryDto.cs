using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Dtos.Subscriptions;

public sealed record PaymentHistoryItemDto(DateTime PeriodStart, string Status, decimal Amount, string Currency,
    string Provider, string Reference);

public sealed record PaymentHistoryPageDto(IReadOnlyList<PaymentHistoryItemDto> Items, string? NextCursor);

public sealed class PaymentHistoryQuery
{
    [StringLength(24)]
    public string? Status { get; init; }

    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }

    [StringLength(512)]
    public string? Cursor { get; init; }

    [Range(1, 50)]
    public int Limit { get; init; } = 10;
}
