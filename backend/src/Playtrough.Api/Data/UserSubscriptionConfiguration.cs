using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class UserSubscriptionConfiguration : IEntityTypeConfiguration<UserSubscription>
{
    public void Configure(EntityTypeBuilder<UserSubscription> entity)
    {
        entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Provider).HasMaxLength(32);
        entity.Property(item => item.ExternalSubscriptionId).HasMaxLength(128);
        entity.Property(item => item.ExternalStatus).HasMaxLength(24);
        entity.Property(item => item.CurrentPeriodStart).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.NextReconcileAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.CancellationStatus).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.CancellationRetryAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.PaidThrough).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.GraceUntil).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.NextRenewalAt).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => new { item.UserId, item.Id });
        entity.HasIndex(item => new { item.Provider, item.NextReconcileAt, item.Id });
        entity.HasIndex(item => new { item.CancellationStatus, item.CancellationRetryAt, item.Id });
        entity.HasIndex(item => new { item.Status, item.PaidThrough, item.Id });
        entity.HasIndex(item => item.CheckoutOwnerId).IsUnique();
        entity.HasIndex(item => new { item.Provider, item.ExternalSubscriptionId }).IsUnique();
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(item => item.Plan).WithMany().HasForeignKey(item => item.PlanId).OnDelete(DeleteBehavior.Restrict);
    }
}
