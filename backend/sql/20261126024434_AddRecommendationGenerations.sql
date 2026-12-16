START TRANSACTION;
CREATE TABLE `RecommendationGenerations` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `UserId` int NOT NULL,
    `OperationId` char(36) NOT NULL,
    `ContextVersion` int NOT NULL,
    `ContextHash` varchar(64) NOT NULL,
    `Provider` varchar(24) NOT NULL,
    `Model` varchar(80) NOT NULL,
    `PromptVersion` varchar(64) NOT NULL,
    `LimitedContext` tinyint(1) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `ExpiresAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_RecommendationGenerations_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE CASCADE
);

CREATE TABLE `RecommendationItems` (
    `GenerationId` bigint NOT NULL,
    `GameId` int NOT NULL,
    `Position` int NOT NULL,
    `Reason` varchar(240) CHARACTER SET utf8mb4 NOT NULL,
    PRIMARY KEY (`GenerationId`, `GameId`),
    CONSTRAINT `FK_RecommendationItems_Games_GameId` FOREIGN KEY (`GameId`) REFERENCES `Games` (`Id`) ON DELETE CASCADE,
    CONSTRAINT `FK_RecommendationItems_RecommendationGenerations_GenerationId` FOREIGN KEY (`GenerationId`) REFERENCES `RecommendationGenerations` (`Id`) ON DELETE CASCADE
);

CREATE INDEX `IX_RecommendationGenerations_UserId_CreatedAt_Id` ON `RecommendationGenerations` (`UserId`, `CreatedAt`, `Id`);

CREATE UNIQUE INDEX `IX_RecommendationGenerations_UserId_OperationId` ON `RecommendationGenerations` (`UserId`, `OperationId`);

CREATE INDEX `IX_RecommendationItems_GameId` ON `RecommendationItems` (`GameId`);

CREATE UNIQUE INDEX `IX_RecommendationItems_GenerationId_Position` ON `RecommendationItems` (`GenerationId`, `Position`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126024434_AddRecommendationGenerations', '10.0.15');

COMMIT;
