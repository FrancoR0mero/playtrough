using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ModerationDecisions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    CaseId = table.Column<long>(type: "bigint", nullable: false),
                    ActorId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    ContentVersion = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PreviousStatus = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    ResultingStatus = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    PreviousVisibility = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    ResultingVisibility = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Source = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ModerationDecisions_ModerationCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ModerationCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationDecisions_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationDecisions_ActorId",
                table: "ModerationDecisions",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationDecisions_CaseId_Action",
                table: "ModerationDecisions",
                columns: new[] { "CaseId", "Action" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModerationDecisions_CreatedAt_Id",
                table: "ModerationDecisions",
                columns: new[] { "CreatedAt", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ModerationDecisions");
        }
    }
}
