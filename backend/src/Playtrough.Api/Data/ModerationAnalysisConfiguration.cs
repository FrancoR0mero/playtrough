using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ModerationAnalysisConfiguration : IEntityTypeConfiguration<ModerationAnalysis>
{
    public void Configure(EntityTypeBuilder<ModerationAnalysis> entity)
    {
        entity.Property(item => item.ContentType).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
        entity.Property(item => item.ContentVersion).HasMaxLength(64);
        entity.Property(item => item.ContentHash).HasMaxLength(64);
        entity.Property(item => item.RequestedModel).HasMaxLength(128);
        entity.Property(item => item.Model).HasMaxLength(128);
        entity.Property(item => item.LastFailure).HasMaxLength(32);
        entity.Property(item => item.ResultJson).HasColumnType("text");
        entity.Property(item => item.Recommendation).HasConversion<string>().HasMaxLength(16);
        entity.HasOne<ModerationPolicyVersion>().WithMany().HasForeignKey(item => item.PolicyVersionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ModerationCase>().WithMany().HasForeignKey(item => item.CaseId).OnDelete(DeleteBehavior.Restrict);
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.NextAttemptAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.LeaseUntil).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.FinishedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.LastRequeuedAt).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => new { item.ContentType, item.ContentId, item.Revision, item.PolicyVersionId }).IsUnique()
            .HasDatabaseName("UX_ModerationAnalyses_ContentRevision");
        entity.HasIndex(item => new { item.Status, item.NextAttemptAt, item.Id });
        entity.HasIndex(item => new { item.Status, item.LeaseUntil, item.Id });
        entity.HasIndex(item => new { item.CreatedAt, item.Id });
    }
}
