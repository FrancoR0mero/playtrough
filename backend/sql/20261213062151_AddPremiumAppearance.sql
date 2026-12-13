START TRANSACTION;
ALTER TABLE `Users` ADD `PremiumTheme` varchar(16) NULL;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261213062151_AddPremiumAppearance', '10.0.15');

COMMIT;
