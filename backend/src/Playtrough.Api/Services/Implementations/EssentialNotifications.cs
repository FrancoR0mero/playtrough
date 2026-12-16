using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Events;

namespace Playtrough.Api.Services.Implementations;

internal static class EssentialNotifications
{
    internal static (NotificationCategory Category, string Message)? Describe(string type) => type switch
    {
        nameof(ModerationDecisionApplied) => (NotificationCategory.Moderation, "Se aplicó una decisión de moderación sobre tu contenido."),
        nameof(AccountSuspensionIssued) => (NotificationCategory.Moderation, "Se aplicó una suspensión temporal a tu cuenta."),
        nameof(ModerationWarningIssued) => (NotificationCategory.Moderation, "Recibiste una advertencia de moderación."),
        nameof(ModerationContentRestored) => (NotificationCategory.Moderation, "Se restauró contenido que estaba oculto por moderación."),
        nameof(ModerationCaseDismissed) => (NotificationCategory.Moderation, "Se cerró uno de tus reportes sin aplicar medidas."),
        nameof(ModerationAppealResolved) => (NotificationCategory.Moderation, "Se resolvió tu apelación de moderación."),
        nameof(SubscriptionActivated) => (NotificationCategory.Account, "Tu suscripción está activa."),
        nameof(PaymentFailed) => (NotificationCategory.Account, "No pudimos procesar el pago de tu suscripción."),
        nameof(SubscriptionExpired) => (NotificationCategory.Account, "Tu suscripción venció."),
        _ => null,
    };
}

internal sealed class EssentialNotificationHandler<T>(AppDbContext db, NotificationDelivery delivery)
    : IOutboxHandler where T : class, IEssentialNotificationEvent
{
    public string EventType => typeof(T).Name;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var change = JsonSerializer.Deserialize<T>(message.Payload, OutboxEvents.Json)
            ?? throw new InvalidOperationException("Invalid essential notification event.");
        if (change.RecipientId <= 0) throw new InvalidOperationException("Invalid essential notification recipient.");
        var notice = EssentialNotifications.Describe(EventType)
            ?? throw new InvalidOperationException("Unknown essential notification event.");

        if (!await db.Users.AnyAsync(user => user.Id == change.RecipientId, ct)) return;
        await delivery.PublishAsync(message.Id, notice.Category,
            new NotificationDraft(change.RecipientId, null, EventType, null, null), ct);
    }
}

internal sealed class ModerationCaseDismissedHandler(AppDbContext db, NotificationDelivery delivery) : IOutboxHandler
{
    public string EventType => nameof(ModerationCaseDismissed);

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var change = JsonSerializer.Deserialize<ModerationCaseDismissed>(message.Payload, OutboxEvents.Json)
            ?? throw new InvalidOperationException("Invalid moderation dismissal event.");
        var reports = db.ContentReports.AsNoTracking().Where(report => report.CaseId == change.CaseId && report.Id <= change.LastReportId);
        long cursor = 0;
        while (true)
        {
            var batch = await reports.Where(report => report.Id > cursor).OrderBy(report => report.Id)
                .Select(report => new { report.Id, report.ReporterId }).Take(100).ToListAsync(ct);
            if (batch.Count == 0) return;
            foreach (var report in batch)
                await delivery.PublishAsync(message.Id, NotificationCategory.Moderation,
                    new NotificationDraft(report.ReporterId, null, EventType, null, null), ct);
            cursor = batch[^1].Id;
        }
    }
}
