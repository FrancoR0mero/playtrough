using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPremiumActivityComparisonBenefit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO `PlanBenefits` (`PlanId`, `Key`, `Value`)
                SELECT plan.`Id`, 'activityComparison', 1
                FROM `SubscriptionPlans` AS plan
                WHERE plan.`Code` = 'Premium'
                  AND NOT EXISTS (
                      SELECT 1 FROM `PlanBenefits` AS benefit
                      WHERE benefit.`PlanId` = plan.`Id` AND benefit.`Key` = 'activityComparison'
                  );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM `PlanBenefits` WHERE `Key` = 'activityComparison';");
        }
    }
}
