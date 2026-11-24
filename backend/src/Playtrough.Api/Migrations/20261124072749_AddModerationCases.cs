using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationCases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CaseId",
                table: "ContentReports",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ModerationCases",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ContentOwnerId = table.Column<int>(type: "int", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    ContentId = table.Column<long>(type: "bigint", nullable: false),
                    ContentVersion = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    AssignedModeratorId = table.Column<int>(type: "int", nullable: true),
                    ConcurrencyToken = table.Column<Guid>(type: "char(36)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationCases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ModerationCases_Users_AssignedModeratorId",
                        column: x => x.AssignedModeratorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ContentReports_CaseId_Id",
                table: "ContentReports",
                columns: new[] { "CaseId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_AssignedModeratorId",
                table: "ModerationCases",
                column: "AssignedModeratorId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_Status_Priority_CreatedAt_Id",
                table: "ModerationCases",
                columns: new[] { "Status", "Priority", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "UX_ModerationCases_TargetVersion",
                table: "ModerationCases",
                columns: new[] { "ContentType", "ContentId", "ContentVersion" },
                unique: true);

            BackfillReports(migrationBuilder);

            migrationBuilder.AlterColumn<long>(
                name: "CaseId",
                table: "ContentReports",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ContentReports_ModerationCases_CaseId",
                table: "ContentReports",
                column: "CaseId",
                principalTable: "ModerationCases",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        private void BackfillReports(MigrationBuilder migrationBuilder)
        {
            var token = ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite"
                ? "hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(6))"
                : "UUID()";
            migrationBuilder.Sql($"""
                INSERT INTO `ModerationCases`
                    (`ContentOwnerId`, `ContentType`, `ContentId`, `ContentVersion`, `Status`, `Priority`, `Source`, `CreatedAt`, `ConcurrencyToken`)
                SELECT MIN(`ContentOwnerId`), `ContentType`, `ContentId`, `ContentVersion`, 'Open',
                    MAX(CASE WHEN `Reason` IN ('Harassment', 'Hate') THEN 1 ELSE 0 END),
                    'Human', MIN(`CreatedAt`), {token}
                FROM `ContentReports`
                GROUP BY `ContentType`, `ContentId`, `ContentVersion`;
                """);
            migrationBuilder.Sql("""
                UPDATE `ContentReports`
                SET `CaseId` = (
                    SELECT item.`Id` FROM `ModerationCases` item
                    WHERE item.`ContentType` = `ContentReports`.`ContentType`
                      AND item.`ContentId` = `ContentReports`.`ContentId`
                      AND item.`ContentVersion` = `ContentReports`.`ContentVersion`
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContentReports_ModerationCases_CaseId",
                table: "ContentReports");

            migrationBuilder.DropTable(
                name: "ModerationCases");

            migrationBuilder.DropIndex(
                name: "IX_ContentReports_CaseId_Id",
                table: "ContentReports");

            migrationBuilder.DropColumn(
                name: "CaseId",
                table: "ContentReports");
        }
    }
}
