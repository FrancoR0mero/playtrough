using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddGroupPhoto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PhotoFileName",
                table: "SocialGroups",
                type: "varchar(37)",
                maxLength: 37,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SocialGroups_PhotoFileName",
                table: "SocialGroups",
                column: "PhotoFileName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SocialGroups_PhotoFileName",
                table: "SocialGroups");

            migrationBuilder.DropColumn(
                name: "PhotoFileName",
                table: "SocialGroups");
        }
    }
}
