using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddUserActivityReportIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Users_CreatedAt",
                table: "Users",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewPublicationEvents_RecordedAt_UserId",
                table: "ReviewPublicationEvents",
                columns: new[] { "RecordedAt", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_LibraryEvents_Type_RecordedAt_UserId",
                table: "LibraryEvents",
                columns: new[] { "Type", "RecordedAt", "UserId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_CreatedAt",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_ReviewPublicationEvents_RecordedAt_UserId",
                table: "ReviewPublicationEvents");

            migrationBuilder.DropIndex(
                name: "IX_LibraryEvents_Type_RecordedAt_UserId",
                table: "LibraryEvents");
        }
    }
}
