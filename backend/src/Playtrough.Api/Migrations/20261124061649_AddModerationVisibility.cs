using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationVisibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HiddenByModeration",
                table: "Users",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HiddenByModeration",
                table: "TimelineEntryComments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HiddenByModeration",
                table: "Reviews",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HiddenByModeration",
                table: "GroupMessages",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Users_AvatarFileName",
                table: "Users",
                column: "AvatarFileName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_AvatarFileName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HiddenByModeration",
                table: "Users");

            migrationBuilder.Sql("""
                UPDATE `TimelineEntries`
                SET `CommentCount` = `CommentCount` + (
                    SELECT COUNT(*) FROM `TimelineEntryComments` c
                    WHERE c.`EntryId` = `TimelineEntries`.`Id` AND c.`HiddenByModeration`
                )
                WHERE EXISTS (
                    SELECT 1 FROM `TimelineEntryComments` c
                    WHERE c.`EntryId` = `TimelineEntries`.`Id` AND c.`HiddenByModeration`
                );
                """);
            migrationBuilder.DropColumn(
                name: "HiddenByModeration",
                table: "TimelineEntryComments");

            RestoreReviewTotals(migrationBuilder);
            migrationBuilder.DropColumn(
                name: "HiddenByModeration",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "HiddenByModeration",
                table: "GroupMessages");
        }

        private void RestoreReviewTotals(MigrationBuilder migrationBuilder)
        {
            if (ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite")
                migrationBuilder.Sql("""
                    UPDATE Games SET
                        RatingCount = RatingCount + (SELECT COUNT(*) FROM Reviews WHERE GameId = Games.Id AND HiddenByModeration),
                        RatingSum = RatingSum + (SELECT SUM(CAST(Rating AS REAL)) FROM Reviews WHERE GameId = Games.Id AND HiddenByModeration)
                    WHERE Id IN (SELECT GameId FROM Reviews WHERE HiddenByModeration);
                    """);
            else
                migrationBuilder.Sql("""
                    UPDATE `Games` AS g
                    INNER JOIN (
                        SELECT `GameId`, COUNT(*) AS `ReviewCount`, SUM(`Rating`) AS `ReviewSum`
                        FROM `Reviews` WHERE `HiddenByModeration` GROUP BY `GameId`
                    ) AS restored ON restored.`GameId` = g.`Id`
                    SET g.`RatingCount` = g.`RatingCount` + restored.`ReviewCount`,
                        g.`RatingSum` = g.`RatingSum` + restored.`ReviewSum`;
                    """);
        }
    }
}
