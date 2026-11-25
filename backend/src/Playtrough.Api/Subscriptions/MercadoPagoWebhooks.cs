using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Events;
using Playtrough.Api.Models;

namespace Playtrough.Api.Subscriptions;

internal sealed record PaymentWebhookReceived(long ReceiptId) : IDomainEvent;

public sealed class MercadoPagoWebhooks(AppDbContext db, TimeProvider clock)
{
    internal async Task StoreAsync(string topic, string eventId, string resourceId, CancellationToken ct)
    {
        var duplicates = db.PaymentWebhookReceipts.AsNoTracking()
            .Where(item => item.Topic == topic && item.EventId == eventId && item.ResourceId == resourceId);
        if (await duplicates.AnyAsync(ct)) return;
        var receipt = new PaymentWebhookReceipt { Topic = topic, EventId = eventId, ResourceId = resourceId, ReceivedAt = clock.GetUtcNow().UtcDateTime };
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            db.PaymentWebhookReceipts.Add(receipt);
            await db.SaveChangesAsync(ct);
            await OutboxEvents.SaveAsync(db, receipt.Id, new PaymentWebhookReceived(receipt.Id), receipt.ReceivedAt, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            if (!await duplicates.AnyAsync(ct)) throw;
        }
        finally { db.Entry(receipt).State = EntityState.Detached; }
    }
}

internal sealed class PaymentWebhookHandler(AppDbContext db, SubscriptionReconciliation reconciliation) : IOutboxHandler
{
    public string EventType => nameof(PaymentWebhookReceived);

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var data = JsonSerializer.Deserialize<PaymentWebhookReceived>(message.Payload, OutboxEvents.Json)
            ?? throw new InvalidOperationException("Invalid payment webhook receipt.");
        var receipt = await db.PaymentWebhookReceipts.AsNoTracking().SingleAsync(item => item.Id == data.ReceiptId, ct);
        await reconciliation.HandleAsync(receipt, ct);
    }
}
