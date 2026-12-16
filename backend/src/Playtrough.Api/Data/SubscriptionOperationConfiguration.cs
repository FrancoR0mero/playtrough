using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class SubscriptionOperationConfiguration : IEntityTypeConfiguration<SubscriptionOperation>
{
    public void Configure(EntityTypeBuilder<SubscriptionOperation> entity)
    {
        entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.PayerEmail).HasMaxLength(256);
        entity.Property(item => item.CheckoutUrl).HasMaxLength(2048);
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.RetryAfter).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => new { item.UserId, item.IdempotencyKey }).IsUnique();
        entity.HasIndex(item => item.SubscriptionId).IsUnique();
        entity.HasOne(item => item.Subscription).WithMany().HasForeignKey(item => item.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
    }
}
