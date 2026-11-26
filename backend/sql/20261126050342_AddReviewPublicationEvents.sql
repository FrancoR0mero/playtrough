START TRANSACTION;
CREATE TABLE `ReviewPublicationEvents` (
    `ReviewId` int NOT NULL,
    `UserId` int NOT NULL,
    `RecordedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`ReviewId`),
    CONSTRAINT `FK_ReviewPublicationEvents_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE CASCADE
);

CREATE INDEX `IX_ReviewPublicationEvents_UserId_RecordedAt` ON `ReviewPublicationEvents` (`UserId`, `RecordedAt`);

INSERT INTO ReviewPublicationEvents (ReviewId, UserId, RecordedAt)
SELECT Id, UserId, CreatedAt FROM Reviews;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126050342_AddReviewPublicationEvents', '10.0.15');

COMMIT;
