using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class RecommendationGenerationConfiguration : IEntityTypeConfiguration<RecommendationGeneration>
{
    public void Configure(EntityTypeBuilder<RecommendationGeneration> entity)
    {
        entity.ToTable("RecommendationGenerations");
        entity.Property(item => item.ContextHash).HasMaxLength(64);
        entity.Property(item => item.Provider).HasMaxLength(24);
        entity.Property(item => item.Model).HasMaxLength(80);
        entity.Property(item => item.PromptVersion).HasMaxLength(64);
        entity.Property(item => item.CreatedAt).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.ExpiresAt).HasConversion(LibraryConversions.Utc);
        entity.HasIndex(item => new { item.UserId, item.CreatedAt, item.Id });
        entity.HasIndex(item => new { item.UserId, item.OperationId }).IsUnique();
        entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        entity.HasMany(item => item.Items).WithOne().HasForeignKey(item => item.GenerationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RecommendationItemConfiguration : IEntityTypeConfiguration<RecommendationItem>
{
    public void Configure(EntityTypeBuilder<RecommendationItem> entity)
    {
        entity.ToTable("RecommendationItems");
        entity.HasKey(item => new { item.GenerationId, item.GameId });
        entity.HasIndex(item => new { item.GenerationId, item.Position }).IsUnique();
        entity.Property(item => item.Reason).HasMaxLength(240).HasAnnotation("MySQL:Charset", "utf8mb4");
        entity.HasOne<Game>().WithMany().HasForeignKey(item => item.GameId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RecommendationUsageConfiguration : IEntityTypeConfiguration<RecommendationUsage>
{
    public void Configure(EntityTypeBuilder<RecommendationUsage> entity)
    {
        entity.ToTable("RecommendationUsage");
        entity.HasKey(item => item.UserId);
        entity.Property(item => item.UserId).ValueGeneratedNever();
        entity.Property(item => item.WindowStart).HasConversion(LibraryConversions.Utc);
        entity.Property(item => item.LeaseExpiresAt).HasConversion(LibraryConversions.Utc);
        entity.HasOne<ApplicationUser>().WithOne().HasForeignKey<RecommendationUsage>(item => item.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
