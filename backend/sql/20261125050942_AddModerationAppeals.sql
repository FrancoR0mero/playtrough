START TRANSACTION;
CREATE TABLE `ModerationAppeals` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `DecisionId` bigint NOT NULL,
    `OwnerId` int NOT NULL,
    `Reason` varchar(500) CHARACTER SET utf8mb4 NOT NULL,
    `Status` varchar(16) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `ResolvedAt` datetime(6) NULL,
    `ResolverId` int NULL,
    `ResolutionReason` varchar(500) CHARACTER SET utf8mb4 NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ModerationAppeals_ModerationDecisions_DecisionId` FOREIGN KEY (`DecisionId`) REFERENCES `ModerationDecisions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ModerationAppeals_Users_OwnerId` FOREIGN KEY (`OwnerId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ModerationAppeals_Users_ResolverId` FOREIGN KEY (`ResolverId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX `IX_ModerationAppeals_DecisionId` ON `ModerationAppeals` (`DecisionId`);

CREATE INDEX `IX_ModerationAppeals_OwnerId` ON `ModerationAppeals` (`OwnerId`);

CREATE INDEX `IX_ModerationAppeals_ResolverId` ON `ModerationAppeals` (`ResolverId`);

CREATE INDEX `IX_ModerationAppeals_Status_CreatedAt_Id` ON `ModerationAppeals` (`Status`, `CreatedAt`, `Id`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125050942_AddModerationAppeals', '10.0.15');

COMMIT;
