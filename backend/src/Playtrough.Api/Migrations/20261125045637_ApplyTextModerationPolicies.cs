using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class ApplyTextModerationPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_ModerationAnalyses_ContentRevision",
                table: "ModerationAnalyses");

            migrationBuilder.DropForeignKey(
                name: "FK_ModerationDecisions_Users_ActorId", table: "ModerationDecisions");

            migrationBuilder.AlterColumn<int>(
                name: "ActorId",
                table: "ModerationDecisions",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddForeignKey(
                name: "FK_ModerationDecisions_Users_ActorId", table: "ModerationDecisions", column: "ActorId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddColumn<string>(
                name: "AnalysisEvidence",
                table: "ModerationCases",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CaseId",
                table: "ModerationAnalyses",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PolicyVersionId",
                table: "ModerationAnalyses",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Recommendation",
                table: "ModerationAnalyses",
                type: "varchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ModerationPolicyVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    FlaggedForReview = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AutomaticHideEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    RulesJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationPolicyVersions", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.InsertData(
                table: "ModerationPolicyVersions",
                columns: new[] { "Id", "AutomaticHideEnabled", "FlaggedForReview", "RulesJson" },
                values: new object[] { 1, false, true, "{}" });

            migrationBuilder.Sql("UPDATE `ModerationAnalyses` SET `PolicyVersionId` = 1;");
            migrationBuilder.AlterColumn<int>(
                name: "PolicyVersionId", table: "ModerationAnalyses", type: "int", nullable: false,
                oldClrType: typeof(int), oldType: "int", oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModerationAnalyses_CaseId",
                table: "ModerationAnalyses",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationAnalyses_PolicyVersionId",
                table: "ModerationAnalyses",
                column: "PolicyVersionId");

            migrationBuilder.CreateIndex(
                name: "UX_ModerationAnalyses_ContentRevision",
                table: "ModerationAnalyses",
                columns: new[] { "ContentType", "ContentId", "Revision", "PolicyVersionId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ModerationAnalyses_ModerationCases_CaseId",
                table: "ModerationAnalyses",
                column: "CaseId",
                principalTable: "ModerationCases",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ModerationAnalyses_ModerationPolicyVersions_PolicyVersionId",
                table: "ModerationAnalyses",
                column: "PolicyVersionId",
                principalTable: "ModerationPolicyVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ModerationAnalyses_ModerationCases_CaseId",
                table: "ModerationAnalyses");

            migrationBuilder.DropForeignKey(
                name: "FK_ModerationAnalyses_ModerationPolicyVersions_PolicyVersionId",
                table: "ModerationAnalyses");

            migrationBuilder.DropTable(
                name: "ModerationPolicyVersions");

            migrationBuilder.DropIndex(
                name: "IX_ModerationAnalyses_CaseId",
                table: "ModerationAnalyses");

            migrationBuilder.DropIndex(
                name: "IX_ModerationAnalyses_PolicyVersionId",
                table: "ModerationAnalyses");

            migrationBuilder.DropIndex(
                name: "UX_ModerationAnalyses_ContentRevision",
                table: "ModerationAnalyses");

            migrationBuilder.DropColumn(
                name: "AnalysisEvidence",
                table: "ModerationCases");

            migrationBuilder.DropColumn(
                name: "CaseId",
                table: "ModerationAnalyses");

            migrationBuilder.DropColumn(
                name: "PolicyVersionId",
                table: "ModerationAnalyses");

            migrationBuilder.DropColumn(
                name: "Recommendation",
                table: "ModerationAnalyses");

            migrationBuilder.DropForeignKey(
                name: "FK_ModerationDecisions_Users_ActorId", table: "ModerationDecisions");

            migrationBuilder.AlterColumn<int>(
                name: "ActorId",
                table: "ModerationDecisions",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
            migrationBuilder.AddForeignKey(
                name: "FK_ModerationDecisions_Users_ActorId", table: "ModerationDecisions", column: "ActorId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);

            migrationBuilder.CreateIndex(
                name: "UX_ModerationAnalyses_ContentRevision",
                table: "ModerationAnalyses",
                columns: new[] { "ContentType", "ContentId", "Revision" },
                unique: true);
        }
    }
}
