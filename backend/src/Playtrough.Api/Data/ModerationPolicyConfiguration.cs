using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class ModerationPolicyConfiguration : IEntityTypeConfiguration<ModerationPolicyVersion>
{
    public void Configure(EntityTypeBuilder<ModerationPolicyVersion> entity)
    {
        entity.Property(item => item.RulesJson).HasColumnType("text");
        entity.HasData(new ModerationPolicyVersion { Id = 1, FlaggedForReview = true, RulesJson = "{}" });
    }
}
