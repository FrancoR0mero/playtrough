using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ModerationPolicyConfiguration : IEntityTypeConfiguration<ModerationPolicyVersion>
{
    public void Configure(EntityTypeBuilder<ModerationPolicyVersion> entity)
    {
        entity.Property(item => item.RulesJson).HasColumnType("text");
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne<ModerationPolicyVersion>().WithMany().HasForeignKey(item => item.PreviousVersionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.CreatedById).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(item => item.PreviousVersionId).IsUnique();
        entity.HasData(new ModerationPolicyVersion { Id = 1, FlaggedForReview = true, RulesJson = "{}" });
    }
}
