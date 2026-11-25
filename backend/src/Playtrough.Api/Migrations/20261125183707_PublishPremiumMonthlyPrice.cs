using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Playtrough.Api.Data;

namespace Playtrough.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261125183707_PublishPremiumMonthlyPrice")]
public sealed class PublishPremiumMonthlyPrice : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // A skipped INSERT leaves the session's last insert ID unchanged.
        migrationBuilder.Sql("DO LAST_INSERT_ID(0);");
        migrationBuilder.Sql("""
            INSERT INTO `SubscriptionPlans` (`Code`, `Version`, `Price`, `Currency`, `Interval`, `IsActive`)
            SELECT plan.`Code`, 2, 8500.00, plan.`Currency`, plan.`Interval`, plan.`IsActive`
            FROM `SubscriptionPlans` AS plan
            WHERE plan.`Code` = 'Premium' AND plan.`Version` = 1 AND plan.`Price` IS NULL
              AND plan.`Currency` = 'ARS' AND plan.`Interval` = 'Month' AND plan.`IsActive` = TRUE
              AND NOT EXISTS (
                  SELECT 1 FROM `SubscriptionPlans` AS newer
                  WHERE newer.`Code` = plan.`Code` AND newer.`Version` > plan.`Version`
              );
            """);
        migrationBuilder.Sql("""
            INSERT INTO `PlanBenefits` (`PlanId`, `Key`, `Value`)
            SELECT LAST_INSERT_ID(), benefit.`Key`, benefit.`Value`
            FROM `PlanBenefits` AS benefit
            INNER JOIN `SubscriptionPlans` AS plan ON plan.`Id` = benefit.`PlanId`
            WHERE plan.`Code` = 'Premium' AND plan.`Version` = 1 AND LAST_INSERT_ID() <> 0;
            """);
    }

    // Published versions remain available for history when rolling back application code.
    protected override void Down(MigrationBuilder migrationBuilder) { }
}
