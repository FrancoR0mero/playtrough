using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ModerationDecisionConfiguration : IEntityTypeConfiguration<ModerationDecision>
{
    public void Configure(EntityTypeBuilder<ModerationDecision> entity)
    {
        entity.Property(item => item.Action).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Reason).HasMaxLength(500).HasAnnotation("MySQL:Charset", "utf8mb4");
        entity.Property(item => item.ContentVersion).HasMaxLength(64);
        entity.Property(item => item.PreviousStatus).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.ResultingStatus).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.PreviousVisibility).HasConversion<string>().HasMaxLength(24);
        entity.Property(item => item.ResultingVisibility).HasConversion<string>().HasMaxLength(24);
        entity.Property(item => item.Source).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.AutomaticCategory).HasMaxLength(128);
        entity.Property(item => item.AutomaticModel).HasMaxLength(128);
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne<ModerationCase>().WithMany().HasForeignKey(item => item.CaseId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => new { item.CaseId, item.Action }).IsUnique();
        entity.HasIndex(item => new { item.CreatedAt, item.Id });
    }
}
