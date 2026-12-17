START TRANSACTION;
ALTER TABLE `SocialGroups` ADD `PhotoFileName` varchar(37) NULL;

CREATE INDEX `IX_SocialGroups_PhotoFileName` ON `SocialGroups` (`PhotoFileName`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261217080419_AddGroupPhoto', '10.0.16');

COMMIT;
