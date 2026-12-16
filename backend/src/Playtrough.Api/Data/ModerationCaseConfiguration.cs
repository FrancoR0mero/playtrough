using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ModerationCaseConfiguration : IEntityTypeConfiguration<ModerationCase>
{
    public void Configure(EntityTypeBuilder<ModerationCase> entity)
    {
        entity.Property(item => item.ContentType).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.ContentVersion).HasMaxLength(64);
        entity.Property(item => item.AnalysisEvidence).HasColumnType("text");
        entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Source).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.EvidenceExpiresAt).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => item.EvidenceExpiresAt);
        entity.Property(item => item.ConcurrencyToken).IsConcurrencyToken();
        entity.HasIndex(item => new { item.ContentType, item.ContentId, item.ContentVersion })
            .HasDatabaseName("UX_ModerationCases_TargetVersion").IsUnique();
        entity.HasIndex(item => new { item.Status, item.Priority, item.CreatedAt, item.Id });
        entity.HasIndex(item => new { item.CreatedAt, item.Status });
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.AssignedModeratorId).OnDelete(DeleteBehavior.Restrict);
    }
}
