using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationEvidenceRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceExpiresAt",
                table: "ModerationCases",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Evidence",
                table: "ContentReports",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            var firstDecision = "(SELECT MIN(d.`CreatedAt`) FROM `ModerationDecisions` d WHERE d.`CaseId` = `ModerationCases`.`Id`)";
            var expiry = ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite"
                ? $"DATETIME({firstDecision}, '+90 days')"
                : $"DATE_ADD({firstDecision}, INTERVAL 90 DAY)";
            migrationBuilder.Sql($"""
                UPDATE `ModerationCases` SET `EvidenceExpiresAt` = {expiry}
                WHERE `Status` IN ('Resolved', 'Dismissed');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_EvidenceExpiresAt",
                table: "ModerationCases",
                column: "EvidenceExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ModerationCases_EvidenceExpiresAt",
                table: "ModerationCases");

            migrationBuilder.DropColumn(
                name: "EvidenceExpiresAt",
                table: "ModerationCases");

            migrationBuilder.Sql("UPDATE `ContentReports` SET `Evidence` = '' WHERE `Evidence` IS NULL;");
            migrationBuilder.AlterColumn<string>(
                name: "Evidence",
                table: "ContentReports",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }
    }
}
