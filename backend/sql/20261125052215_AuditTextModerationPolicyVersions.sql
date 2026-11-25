START TRANSACTION;
ALTER TABLE `ModerationPolicyVersions` ADD `AnalysisEnabled` tinyint(1) NOT NULL DEFAULT TRUE;

ALTER TABLE `ModerationPolicyVersions` ADD `CreatedAt` datetime(6) NULL;

ALTER TABLE `ModerationPolicyVersions` ADD `CreatedById` int NULL;

ALTER TABLE `ModerationPolicyVersions` ADD `PreviousVersionId` int NULL;

CREATE INDEX `IX_ModerationPolicyVersions_CreatedById` ON `ModerationPolicyVersions` (`CreatedById`);

CREATE UNIQUE INDEX `IX_ModerationPolicyVersions_PreviousVersionId` ON `ModerationPolicyVersions` (`PreviousVersionId`);

ALTER TABLE `ModerationPolicyVersions` ADD CONSTRAINT `FK_ModerationPolicyVersions_ModerationPolicyVersions_PreviousVe~` FOREIGN KEY (`PreviousVersionId`) REFERENCES `ModerationPolicyVersions` (`Id`) ON DELETE RESTRICT;

ALTER TABLE `ModerationPolicyVersions` ADD CONSTRAINT `FK_ModerationPolicyVersions_Users_CreatedById` FOREIGN KEY (`CreatedById`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125052215_AuditTextModerationPolicyVersions', '10.0.15');

COMMIT;
