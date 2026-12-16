using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Playtrough.Api.Models;

namespace Playtrough.Api.Data;

internal sealed class SubscriptionPlanConfiguration(bool usesSqlite) : IEntityTypeConfiguration<SubscriptionPlan>
{
    public void Configure(EntityTypeBuilder<SubscriptionPlan> entity)
    {
        // EF stores decimals as text on SQLite. Compare using numeric affinity in that provider's check.
        var price = usesSqlite ? "CAST(`Price` AS NUMERIC)" : "`Price`";
        entity.ToTable("SubscriptionPlans", table =>
        {
            table.HasCheckConstraint("CK_SubscriptionPlans_Version", "`Version` > 0");
            table.HasCheckConstraint("CK_SubscriptionPlans_Terms", $"""
                (`Code` = 'Free' AND `Price` IS NOT NULL AND {price} = 0 AND `Interval` IS NULL)
                OR (`Code` = 'Premium' AND `Interval` IS NOT NULL AND `Interval` = 'Month' AND (`Price` IS NULL OR {price} > 0))
                """);
        });
        entity.Property(plan => plan.Code).HasConversion<string>().HasMaxLength(16);
        entity.Property(plan => plan.Price).HasPrecision(12, 2);
        entity.Property(plan => plan.Currency).HasMaxLength(3);
        entity.Property(plan => plan.Interval).HasConversion<string>().HasMaxLength(16);
        entity.HasIndex(plan => new { plan.Code, plan.Version }).IsUnique();
        entity.HasMany(plan => plan.Benefits).WithOne().HasForeignKey(benefit => benefit.PlanId).OnDelete(DeleteBehavior.Restrict);
        entity.HasData(
            new SubscriptionPlan { Id = 1, Code = SubscriptionPlanCode.Free, Version = 1, Price = 0m, Currency = "ARS", IsActive = true },
            new SubscriptionPlan { Id = 2, Code = SubscriptionPlanCode.Premium, Version = 1, Currency = "ARS", Interval = SubscriptionInterval.Month, IsActive = true });
    }
}

internal sealed class PlanBenefitConfiguration : IEntityTypeConfiguration<PlanBenefit>
{
    public void Configure(EntityTypeBuilder<PlanBenefit> entity)
    {
        entity.ToTable("PlanBenefits", table =>
            table.HasCheckConstraint("CK_PlanBenefits_Value", "`Value` >= 0"));
        entity.HasKey(benefit => new { benefit.PlanId, benefit.Key });
        entity.Property(benefit => benefit.Key).HasMaxLength(64);
        entity.HasData(
            new PlanBenefit { PlanId = 1, Key = PlanBenefit.RecommendationsPerDay, Value = 3 },
            new PlanBenefit { PlanId = 2, Key = PlanBenefit.RecommendationsPerDay, Value = 15 },
            new PlanBenefit { PlanId = 2, Key = PlanBenefit.ActivityComparison, Value = 1 });
    }
}
