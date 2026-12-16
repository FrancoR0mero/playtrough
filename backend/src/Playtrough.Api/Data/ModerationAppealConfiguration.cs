using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ModerationAppealConfiguration : IEntityTypeConfiguration<ModerationAppeal>
{
    public void Configure(EntityTypeBuilder<ModerationAppeal> entity)
    {
        entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Reason).HasMaxLength(500).HasAnnotation("MySQL:Charset", "utf8mb4");
        entity.Property(item => item.ResolutionReason).HasMaxLength(500).HasAnnotation("MySQL:Charset", "utf8mb4");
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.ResolvedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne(item => item.Decision).WithMany().HasForeignKey(item => item.DecisionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.OwnerId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.ResolverId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => item.DecisionId).IsUnique();
        entity.HasIndex(item => new { item.Status, item.CreatedAt, item.Id });
    }
}
