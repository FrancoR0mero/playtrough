using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddContentReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContentReports",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ReporterId = table.Column<int>(type: "int", nullable: false),
                    ContentOwnerId = table.Column<int>(type: "int", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    ContentId = table.Column<long>(type: "bigint", nullable: false),
                    ContentVersion = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Reason = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Evidence = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContentReports_Users_ReporterId",
                        column: x => x.ReporterId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ContentReports_ContentType_ContentId_ContentVersion",
                table: "ContentReports",
                columns: new[] { "ContentType", "ContentId", "ContentVersion" });

            migrationBuilder.CreateIndex(
                name: "UX_ContentReports_Reporter_TargetVersion",
                table: "ContentReports",
                columns: new[] { "ReporterId", "ContentType", "ContentId", "ContentVersion" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContentReports");
        }
    }
}
