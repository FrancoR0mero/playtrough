using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AuditTextModerationPolicyVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AnalysisEnabled",
                table: "ModerationPolicyVersions",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "ModerationPolicyVersions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CreatedById",
                table: "ModerationPolicyVersions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreviousVersionId",
                table: "ModerationPolicyVersions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModerationPolicyVersions_CreatedById",
                table: "ModerationPolicyVersions",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationPolicyVersions_PreviousVersionId",
                table: "ModerationPolicyVersions",
                column: "PreviousVersionId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ModerationPolicyVersions_ModerationPolicyVersions_PreviousVe~",
                table: "ModerationPolicyVersions",
                column: "PreviousVersionId",
                principalTable: "ModerationPolicyVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ModerationPolicyVersions_Users_CreatedById",
                table: "ModerationPolicyVersions",
                column: "CreatedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ModerationPolicyVersions_ModerationPolicyVersions_PreviousVe~",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropForeignKey(
                name: "FK_ModerationPolicyVersions_Users_CreatedById",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropIndex(
                name: "IX_ModerationPolicyVersions_CreatedById",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropIndex(
                name: "IX_ModerationPolicyVersions_PreviousVersionId",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropColumn(
                name: "AnalysisEnabled",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropColumn(
                name: "CreatedById",
                table: "ModerationPolicyVersions");

            migrationBuilder.DropColumn(
                name: "PreviousVersionId",
                table: "ModerationPolicyVersions");
        }
    }
}
