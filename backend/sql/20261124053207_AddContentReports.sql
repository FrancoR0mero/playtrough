START TRANSACTION;
CREATE TABLE `ContentReports` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `ReporterId` int NOT NULL,
    `ContentOwnerId` int NOT NULL,
    `ContentType` varchar(16) NOT NULL,
    `ContentId` bigint NOT NULL,
    `ContentVersion` varchar(64) NOT NULL,
    `Reason` varchar(16) NOT NULL,
    `Evidence` text NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ContentReports_Users_ReporterId` FOREIGN KEY (`ReporterId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_ContentReports_ContentType_ContentId_ContentVersion` ON `ContentReports` (`ContentType`, `ContentId`, `ContentVersion`);

CREATE UNIQUE INDEX `UX_ContentReports_Reporter_TargetVersion` ON `ContentReports` (`ReporterId`, `ContentType`, `ContentId`, `ContentVersion`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261124053207_AddContentReports', '10.0.15');

COMMIT;
