START TRANSACTION;
CREATE TABLE `RecommendationUsage` (
    `UserId` int NOT NULL,
    `WindowStart` datetime(6) NOT NULL,
    `Used` int NOT NULL,
    `FailedAttempts` int NOT NULL,
    `LeaseId` char(36) NULL,
    `LeaseExpiresAt` datetime(6) NULL,
    PRIMARY KEY (`UserId`),
    CONSTRAINT `FK_RecommendationUsage_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE CASCADE
);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126025454_AddRecommendationUsage', '10.0.15');

COMMIT;
