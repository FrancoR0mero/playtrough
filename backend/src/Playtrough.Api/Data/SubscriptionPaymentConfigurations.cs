using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class PaymentWebhookReceiptConfiguration : IEntityTypeConfiguration<PaymentWebhookReceipt>
{
    public void Configure(EntityTypeBuilder<PaymentWebhookReceipt> entity)
    {
        entity.Property(item => item.Topic).HasMaxLength(32);
        entity.Property(item => item.EventId).HasMaxLength(128);
        entity.Property(item => item.ResourceId).HasMaxLength(128);
        entity.Property(item => item.ReceivedAt).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => new { item.Topic, item.EventId, item.ResourceId }).IsUnique();
    }
}

internal sealed class PaymentRecordConfiguration : IEntityTypeConfiguration<PaymentRecord>
{
    public void Configure(EntityTypeBuilder<PaymentRecord> entity)
    {
        entity.Property(item => item.Provider).HasMaxLength(32);
        entity.Property(item => item.ExternalPaymentId).HasMaxLength(128);
        entity.Property(item => item.ExternalInvoiceId).HasMaxLength(128);
        entity.Property(item => item.Status).HasMaxLength(24);
        entity.Property(item => item.Amount).HasPrecision(12, 2);
        entity.Property(item => item.RefundedAmount).HasPrecision(12, 2);
        entity.Property(item => item.Currency).HasMaxLength(3);
        entity.Property(item => item.ApprovedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.ProviderUpdatedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.PeriodStart).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.PeriodEnd).HasConversion(LibraryConversions.Utc);
        entity.HasOne<UserSubscription>().WithMany().HasForeignKey(item => item.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => new { item.Provider, item.ExternalPaymentId }).IsUnique();
        entity.HasIndex(item => new { item.Provider, item.ExternalInvoiceId });
        entity.HasIndex(item => new { item.SubscriptionId, item.ApprovedAt, item.Id });
        entity.HasIndex(item => item.ApprovedAt);
    }
}

internal sealed class SubscriptionPaymentRefundConfiguration : IEntityTypeConfiguration<SubscriptionPaymentRefund>
{
    public void Configure(EntityTypeBuilder<SubscriptionPaymentRefund> entity)
    {
        entity.Property(item => item.Amount).HasPrecision(12, 2);
        entity.Property(item => item.RecordedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne(item => item.Payment).WithMany().HasForeignKey(item => item.PaymentRecordId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => item.RecordedAt);
    }
}

internal sealed class SubscriptionStateHistoryConfiguration : IEntityTypeConfiguration<SubscriptionStateHistory>
{
    public void Configure(EntityTypeBuilder<SubscriptionStateHistory> entity)
    {
        entity.Property(item => item.Reason).HasMaxLength(32);
        entity.Property(item => item.PreviousStatus).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.PaidThrough).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.GraceUntil).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.RecordedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne<UserSubscription>().WithMany().HasForeignKey(item => item.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => new { item.SubscriptionId, item.RecordedAt, item.Id });
        entity.HasIndex(item => item.RecordedAt);
    }
}
