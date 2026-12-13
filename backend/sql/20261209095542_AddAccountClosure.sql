START TRANSACTION;
ALTER TABLE `Users` ADD `ClosedAt` datetime(6) NULL;

ALTER TABLE `Users` ADD `ClosureContact` longtext NULL;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261209095542_AddAccountClosure', '10.0.15');

COMMIT;
