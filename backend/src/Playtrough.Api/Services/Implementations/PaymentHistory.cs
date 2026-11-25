using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Subscriptions;

namespace Playtrough.Api.Services.Implementations;

public sealed class PaymentHistory(AppDbContext db, IDataProtectionProvider protection)
{
    private sealed record Position(DateTime PeriodStart, long Id);

    internal static bool SupportsStatus(string? status)
        => status is null or "approved" or "rejected" or "refunded" or "charged_back";

    internal async Task<PaymentHistoryPageDto?> ListAsync(int userId, PaymentHistoryQuery filters, CancellationToken ct)
    {
        var protector = protection.CreateProtector("Playtrough.PaymentHistory.v1",
            FormattableString.Invariant($"{userId}:{filters.Status}:{filters.From:yyyy-MM-dd}:{filters.To:yyyy-MM-dd}"));
        var query = from payment in db.PaymentRecords.AsNoTracking()
                    join subscription in db.UserSubscriptions on payment.SubscriptionId equals subscription.Id
                    where subscription.UserId == userId
                    select payment;
        if (filters.Status is { } status) query = query.Where(payment => payment.Status == status);
        if (filters.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(payment => payment.PeriodStart >= start);
        }
        if (filters.To is { } to && to != DateOnly.MaxValue)
        {
            var endExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(payment => payment.PeriodStart < endExclusive);
        }
        if (filters.Cursor is { } cursor)
        {
            var position = Decode(protector, cursor);
            if (position is null) return null;
            query = query.Where(payment => payment.PeriodStart < position.PeriodStart
                || payment.PeriodStart == position.PeriodStart && payment.Id < position.Id);
        }

        var rows = await query.OrderByDescending(payment => payment.PeriodStart).ThenByDescending(payment => payment.Id)
            .Take(filters.Limit + 1)
            .Select(payment => new
            {
                payment.Id,
                Item = new PaymentHistoryItemDto(payment.PeriodStart, payment.Status, payment.Amount,
                    payment.Currency, payment.Provider, payment.ExternalPaymentId),
            }).ToArrayAsync(ct);
        var items = rows.Take(filters.Limit).Select(row => row.Item).ToArray();
        if (rows.Length <= filters.Limit) return new(items, null);
        var last = rows[filters.Limit - 1];
        return new(items, protector.Protect(JsonSerializer.Serialize(new Position(last.Item.PeriodStart, last.Id))));
    }

    private static Position? Decode(IDataProtector protector, string cursor)
    {
        try { return JsonSerializer.Deserialize<Position>(protector.Unprotect(cursor)); }
        catch (Exception error) when (error is CryptographicException or FormatException or JsonException) { return null; }
    }
}
