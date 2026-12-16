START TRANSACTION;
ALTER TABLE `ContentReports` ADD `CaseId` bigint NULL;

CREATE TABLE `ModerationCases` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `ContentOwnerId` int NOT NULL,
    `ContentType` varchar(16) NOT NULL,
    `ContentId` bigint NOT NULL,
    `ContentVersion` varchar(64) NOT NULL,
    `Status` varchar(16) NOT NULL,
    `Priority` int NOT NULL,
    `Source` varchar(16) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `AssignedModeratorId` int NULL,
    `ConcurrencyToken` char(36) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ModerationCases_Users_AssignedModeratorId` FOREIGN KEY (`AssignedModeratorId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_ContentReports_CaseId_Id` ON `ContentReports` (`CaseId`, `Id`);

CREATE INDEX `IX_ModerationCases_AssignedModeratorId` ON `ModerationCases` (`AssignedModeratorId`);

CREATE INDEX `IX_ModerationCases_Status_Priority_CreatedAt_Id` ON `ModerationCases` (`Status`, `Priority`, `CreatedAt`, `Id`);

CREATE UNIQUE INDEX `UX_ModerationCases_TargetVersion` ON `ModerationCases` (`ContentType`, `ContentId`, `ContentVersion`);

INSERT INTO `ModerationCases`
    (`ContentOwnerId`, `ContentType`, `ContentId`, `ContentVersion`, `Status`, `Priority`, `Source`, `CreatedAt`, `ConcurrencyToken`)
SELECT MIN(`ContentOwnerId`), `ContentType`, `ContentId`, `ContentVersion`, 'Open',
    MAX(CASE WHEN `Reason` IN ('Harassment', 'Hate') THEN 1 ELSE 0 END),
    'Human', MIN(`CreatedAt`), UUID()
FROM `ContentReports`
GROUP BY `ContentType`, `ContentId`, `ContentVersion`;

UPDATE `ContentReports`
SET `CaseId` = (
    SELECT item.`Id` FROM `ModerationCases` item
    WHERE item.`ContentType` = `ContentReports`.`ContentType`
      AND item.`ContentId` = `ContentReports`.`ContentId`
      AND item.`ContentVersion` = `ContentReports`.`ContentVersion`
);

ALTER TABLE `ContentReports` MODIFY `CaseId` bigint NOT NULL;

ALTER TABLE `ContentReports` ADD CONSTRAINT `FK_ContentReports_ModerationCases_CaseId` FOREIGN KEY (`CaseId`) REFERENCES `ModerationCases` (`Id`) ON DELETE RESTRICT;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261124072749_AddModerationCases', '10.0.15');

COMMIT;
