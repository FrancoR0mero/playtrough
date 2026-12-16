START TRANSACTION;
ALTER TABLE `TimelineEntryComments` ADD `ModerationRevision` char(36) NULL;

ALTER TABLE `Reviews` ADD `ModerationRevision` char(36) NULL;

CREATE TABLE `ModerationAnalyses` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `ContentType` varchar(16) NOT NULL,
    `ContentId` bigint NOT NULL,
    `Revision` char(36) NOT NULL,
    `ContentVersion` varchar(64) NOT NULL,
    `ContentHash` varchar(64) NOT NULL,
    `RequestedModel` varchar(128) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `Status` varchar(16) NOT NULL,
    `Attempts` int NOT NULL,
    `TotalAttempts` int NOT NULL,
    `RequeueCount` int NOT NULL,
    `LastRequeuedById` int NULL,
    `LastRequeuedAt` datetime(6) NULL,
    `LastFailure` varchar(32) NULL,
    `NextAttemptAt` datetime(6) NOT NULL,
    `LeaseId` char(36) NULL,
    `LeaseUntil` datetime(6) NULL,
    `FinishedAt` datetime(6) NULL,
    `Model` varchar(128) NULL,
    `ResultJson` text NULL,
    PRIMARY KEY (`Id`)
);

CREATE INDEX `IX_ModerationAnalyses_CreatedAt_Id` ON `ModerationAnalyses` (`CreatedAt`, `Id`);

CREATE INDEX `IX_ModerationAnalyses_Status_LeaseUntil_Id` ON `ModerationAnalyses` (`Status`, `LeaseUntil`, `Id`);

CREATE INDEX `IX_ModerationAnalyses_Status_NextAttemptAt_Id` ON `ModerationAnalyses` (`Status`, `NextAttemptAt`, `Id`);

CREATE UNIQUE INDEX `UX_ModerationAnalyses_ContentRevision` ON `ModerationAnalyses` (`ContentType`, `ContentId`, `Revision`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125044029_AddTextModerationAnalyses', '10.0.15');

COMMIT;
