using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class RecordAutomaticModerationDecisionAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AutomaticCategory",
                table: "ModerationDecisions",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AutomaticModel",
                table: "ModerationDecisions",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AutomaticPolicyVersionId",
                table: "ModerationDecisions",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutomaticCategory",
                table: "ModerationDecisions");

            migrationBuilder.DropColumn(
                name: "AutomaticModel",
                table: "ModerationDecisions");

            migrationBuilder.DropColumn(
                name: "AutomaticPolicyVersionId",
                table: "ModerationDecisions");
        }
    }
}
