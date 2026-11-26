using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewPublicationEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReviewPublicationEvents",
                columns: table => new
                {
                    ReviewId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewPublicationEvents", x => x.ReviewId);
                    table.ForeignKey(
                        name: "FK_ReviewPublicationEvents_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewPublicationEvents_UserId_RecordedAt",
                table: "ReviewPublicationEvents",
                columns: new[] { "UserId", "RecordedAt" });

            migrationBuilder.Sql("""
                INSERT INTO ReviewPublicationEvents (ReviewId, UserId, RecordedAt)
                SELECT Id, UserId, CreatedAt FROM Reviews;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReviewPublicationEvents");
        }
    }
}
