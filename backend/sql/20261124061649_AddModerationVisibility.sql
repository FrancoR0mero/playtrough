START TRANSACTION;
ALTER TABLE `Users` ADD `HiddenByModeration` tinyint(1) NOT NULL DEFAULT FALSE;

ALTER TABLE `TimelineEntryComments` ADD `HiddenByModeration` tinyint(1) NOT NULL DEFAULT FALSE;

ALTER TABLE `Reviews` ADD `HiddenByModeration` tinyint(1) NOT NULL DEFAULT FALSE;

ALTER TABLE `GroupMessages` ADD `HiddenByModeration` tinyint(1) NOT NULL DEFAULT FALSE;

CREATE INDEX `IX_Users_AvatarFileName` ON `Users` (`AvatarFileName`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261124061649_AddModerationVisibility', '10.0.15');

COMMIT;
