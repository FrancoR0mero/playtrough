START TRANSACTION;
ALTER TABLE `ModerationCases` ADD `EvidenceExpiresAt` datetime(6) NULL;

ALTER TABLE `ContentReports` MODIFY `Evidence` text NULL;

UPDATE `ModerationCases` SET `EvidenceExpiresAt` = DATE_ADD((SELECT MIN(d.`CreatedAt`) FROM `ModerationDecisions` d WHERE d.`CaseId` = `ModerationCases`.`Id`), INTERVAL 90 DAY)
WHERE `Status` IN ('Resolved', 'Dismissed');

CREATE INDEX `IX_ModerationCases_EvidenceExpiresAt` ON `ModerationCases` (`EvidenceExpiresAt`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125010020_AddModerationEvidenceRetention', '10.0.15');

COMMIT;
