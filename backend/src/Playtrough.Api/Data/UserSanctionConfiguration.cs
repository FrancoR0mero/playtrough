using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class UserSanctionConfiguration : IEntityTypeConfiguration<UserSanction>
{
    public void Configure(EntityTypeBuilder<UserSanction> entity)
    {
        entity.Property(item => item.Kind).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Reason).HasMaxLength(500);
        entity.Property(item => item.ReviewReason).HasMaxLength(500);
        entity.Property(item => item.StartsAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.EndsAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.ReviewedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(item => item.Decision).WithMany().HasForeignKey(item => item.DecisionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => item.DecisionId).IsUnique();
        entity.HasIndex(item => new { item.UserId, item.Kind, item.ReviewedAt, item.EndsAt });
        entity.HasIndex(item => new { item.StartsAt, item.Id });
    }
}
