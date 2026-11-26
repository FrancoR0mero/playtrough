START TRANSACTION;
CREATE INDEX `IX_ModerationCases_CreatedAt_Status` ON `ModerationCases` (`CreatedAt`, `Status`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126061449_AddModerationMetricsCaseIndex', '10.0.15');

COMMIT;
