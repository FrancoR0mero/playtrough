using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ContentReportConfiguration : IEntityTypeConfiguration<ContentReport>
{
    public void Configure(EntityTypeBuilder<ContentReport> entity)
    {
        entity.Property(report => report.ContentType).HasConversion<string>().HasMaxLength(16);
        entity.Property(report => report.Reason).HasConversion<string>().HasMaxLength(16);
        entity.Property(report => report.ContentVersion).HasMaxLength(64);
        entity.Property(report => report.Evidence).HasColumnType("text");
        entity.Property(report => report.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne(report => report.Case).WithMany(item => item.Reports).HasForeignKey(report => report.CaseId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(report => new { report.CaseId, report.Id });
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(report => report.ReporterId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(report => new { report.ReporterId, report.ContentType, report.ContentId, report.ContentVersion })
            .HasDatabaseName("UX_ContentReports_Reporter_TargetVersion").IsUnique();
        entity.HasIndex(report => new { report.ContentType, report.ContentId, report.ContentVersion });
    }
}
