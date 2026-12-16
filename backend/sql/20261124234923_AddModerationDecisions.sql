START TRANSACTION;
CREATE TABLE `ModerationDecisions` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `CaseId` bigint NOT NULL,
    `ActorId` int NOT NULL,
    `Action` varchar(16) NOT NULL,
    `Reason` varchar(500) CHARACTER SET utf8mb4 NOT NULL,
    `ContentVersion` varchar(64) NOT NULL,
    `PreviousStatus` varchar(16) NOT NULL,
    `ResultingStatus` varchar(16) NOT NULL,
    `PreviousVisibility` varchar(24) NOT NULL,
    `ResultingVisibility` varchar(24) NOT NULL,
    `Source` varchar(16) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ModerationDecisions_ModerationCases_CaseId` FOREIGN KEY (`CaseId`) REFERENCES `ModerationCases` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ModerationDecisions_Users_ActorId` FOREIGN KEY (`ActorId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_ModerationDecisions_ActorId` ON `ModerationDecisions` (`ActorId`);

CREATE UNIQUE INDEX `IX_ModerationDecisions_CaseId_Action` ON `ModerationDecisions` (`CaseId`, `Action`);

CREATE INDEX `IX_ModerationDecisions_CreatedAt_Id` ON `ModerationDecisions` (`CreatedAt`, `Id`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261124234923_AddModerationDecisions', '10.0.15');

COMMIT;
