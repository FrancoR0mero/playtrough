using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddTextModerationAnalyses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ModerationRevision",
                table: "TimelineEntryComments",
                type: "char(36)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ModerationRevision",
                table: "Reviews",
                type: "char(36)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ModerationAnalyses",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ContentType = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    ContentId = table.Column<long>(type: "bigint", nullable: false),
                    Revision = table.Column<Guid>(type: "char(36)", nullable: false),
                    ContentVersion = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ContentHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    RequestedModel = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    TotalAttempts = table.Column<int>(type: "int", nullable: false),
                    RequeueCount = table.Column<int>(type: "int", nullable: false),
                    LastRequeuedById = table.Column<int>(type: "int", nullable: true),
                    LastRequeuedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LastFailure = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LeaseId = table.Column<Guid>(type: "char(36)", nullable: true),
                    LeaseUntil = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Model = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ResultJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationAnalyses", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationAnalyses_CreatedAt_Id",
                table: "ModerationAnalyses",
                columns: new[] { "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationAnalyses_Status_LeaseUntil_Id",
                table: "ModerationAnalyses",
                columns: new[] { "Status", "LeaseUntil", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationAnalyses_Status_NextAttemptAt_Id",
                table: "ModerationAnalyses",
                columns: new[] { "Status", "NextAttemptAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "UX_ModerationAnalyses_ContentRevision",
                table: "ModerationAnalyses",
                columns: new[] { "ContentType", "ContentId", "Revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ModerationAnalyses");

            migrationBuilder.DropColumn(
                name: "ModerationRevision",
                table: "TimelineEntryComments");

            migrationBuilder.DropColumn(
                name: "ModerationRevision",
                table: "Reviews");
        }
    }
}
