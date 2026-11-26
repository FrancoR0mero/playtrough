START TRANSACTION;
CREATE INDEX `IX_Users_CreatedAt` ON `Users` (`CreatedAt`);

CREATE INDEX `IX_ReviewPublicationEvents_RecordedAt_UserId` ON `ReviewPublicationEvents` (`RecordedAt`, `UserId`);

CREATE INDEX `IX_LibraryEvents_Type_RecordedAt_UserId` ON `LibraryEvents` (`Type`, `RecordedAt`, `UserId`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126051530_AddUserActivityReportIndexes', '10.0.15');

COMMIT;
