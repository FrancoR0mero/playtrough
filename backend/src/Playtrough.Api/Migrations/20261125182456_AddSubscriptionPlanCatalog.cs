using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionPlanCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubscriptionPlans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Code = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    Interval = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPlans", x => x.Id);
                    table.CheckConstraint("CK_SubscriptionPlans_Terms", "(`Code` = 'Free' AND `Price` IS NOT NULL AND `Price` = 0 AND `Interval` IS NULL)\nOR (`Code` = 'Premium' AND `Interval` IS NOT NULL AND `Interval` = 'Month' AND (`Price` IS NULL OR `Price` > 0))");
                    table.CheckConstraint("CK_SubscriptionPlans_Version", "`Version` > 0");
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlanBenefits",
                columns: table => new
                {
                    PlanId = table.Column<int>(type: "int", nullable: false),
                    Key = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Value = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanBenefits", x => new { x.PlanId, x.Key });
                    table.CheckConstraint("CK_PlanBenefits_Value", "`Value` >= 0");
                    table.ForeignKey(
                        name: "FK_PlanBenefits_SubscriptionPlans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "SubscriptionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.InsertData(
                table: "SubscriptionPlans",
                columns: new[] { "Id", "Code", "Currency", "Interval", "IsActive", "Price", "Version" },
                values: new object[,]
                {
                    { 1, "Free", "ARS", null, true, 0m, 1 },
                    { 2, "Premium", "ARS", "Month", true, null, 1 }
                });

            migrationBuilder.InsertData(
                table: "PlanBenefits",
                columns: new[] { "Key", "PlanId", "Value" },
                values: new object[,]
                {
                    { "recommendationsPerDay", 1, 3 },
                    { "recommendationsPerDay", 2, 15 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPlans_Code_Version",
                table: "SubscriptionPlans",
                columns: new[] { "Code", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanBenefits");

            migrationBuilder.DropTable(
                name: "SubscriptionPlans");
        }
    }
}
