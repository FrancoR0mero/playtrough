using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Playtrough.Api.Data;

namespace Playtrough.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261124062300_UpdateReviewDeletionTriggerForModeration")]
public sealed class UpdateReviewDeletionTriggerForModeration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        => ReplaceTrigger(migrationBuilder, visibleOnly: true);

    protected override void Down(MigrationBuilder migrationBuilder)
        => ReplaceTrigger(migrationBuilder, visibleOnly: false);

    private void ReplaceTrigger(MigrationBuilder migrationBuilder, bool visibleOnly)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS `TR_Users_DeleteReviewRatings`;");
        // Cascading review deletes bypass child triggers. Hidden ratings were already removed.
        if (ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            var visible = visibleOnly ? " AND NOT HiddenByModeration" : "";
            migrationBuilder.Sql($"""
                CREATE TRIGGER TR_Users_DeleteReviewRatings BEFORE DELETE ON Users
                BEGIN
                    UPDATE Games SET
                        RatingCount = RatingCount - (SELECT COUNT(*) FROM Reviews WHERE UserId = OLD.Id AND GameId = Games.Id{visible}),
                        RatingSum = RatingSum - (SELECT SUM(CAST(Rating AS REAL)) FROM Reviews WHERE UserId = OLD.Id AND GameId = Games.Id{visible})
                    WHERE Id IN (SELECT GameId FROM Reviews WHERE UserId = OLD.Id{visible});
                END;
                """);
        }
        else
        {
            var visible = visibleOnly ? " AND NOT `HiddenByModeration`" : "";
            migrationBuilder.Sql($"""
                CREATE TRIGGER `TR_Users_DeleteReviewRatings` BEFORE DELETE ON `Users`
                FOR EACH ROW
                UPDATE `Games` AS g
                INNER JOIN (
                    SELECT `GameId`, COUNT(*) AS `ReviewCount`, SUM(`Rating`) AS `ReviewSum`
                    FROM `Reviews` WHERE `UserId` = OLD.`Id`{visible} GROUP BY `GameId`
                ) AS removed ON removed.`GameId` = g.`Id`
                SET g.`RatingCount` = g.`RatingCount` - removed.`ReviewCount`,
                    g.`RatingSum` = g.`RatingSum` - removed.`ReviewSum`;
                """);
        }
    }
}
