START TRANSACTION;
DROP TRIGGER IF EXISTS `TR_Users_DeleteReviewRatings`;

CREATE TRIGGER `TR_Users_DeleteReviewRatings` BEFORE DELETE ON `Users`
FOR EACH ROW
UPDATE `Games` AS g
INNER JOIN (
    SELECT `GameId`, COUNT(*) AS `ReviewCount`, SUM(`Rating`) AS `ReviewSum`
    FROM `Reviews` WHERE `UserId` = OLD.`Id` AND NOT `HiddenByModeration` GROUP BY `GameId`
) AS removed ON removed.`GameId` = g.`Id`
SET g.`RatingCount` = g.`RatingCount` - removed.`ReviewCount`,
    g.`RatingSum` = g.`RatingSum` - removed.`ReviewSum`;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261124062300_UpdateReviewDeletionTriggerForModeration', '10.0.15');

COMMIT;
