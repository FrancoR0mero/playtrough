using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ReviewPublicationEventConfiguration : IEntityTypeConfiguration<ReviewPublicationEvent>
{
    public void Configure(EntityTypeBuilder<ReviewPublicationEvent> entity)
    {
        entity.ToTable("ReviewPublicationEvents");
        entity.HasKey(item => item.ReviewId);
        entity.Property(item => item.ReviewId).ValueGeneratedNever();
        entity.Property(item => item.RecordedAt).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => new { item.UserId, item.RecordedAt });
        entity.HasIndex(item => new { item.RecordedAt, item.UserId });
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
