START TRANSACTION;
DROP INDEX UX_ModerationAnalyses_ContentRevision ON ModerationAnalyses;

ALTER TABLE `ModerationDecisions` DROP CONSTRAINT `FK_ModerationDecisions_Users_ActorId`;

ALTER TABLE `ModerationDecisions` MODIFY `ActorId` int NULL;

ALTER TABLE `ModerationDecisions` ADD CONSTRAINT `FK_ModerationDecisions_Users_ActorId` FOREIGN KEY (`ActorId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT;

ALTER TABLE `ModerationCases` ADD `AnalysisEvidence` text NULL;

ALTER TABLE `ModerationAnalyses` ADD `CaseId` bigint NULL;

ALTER TABLE `ModerationAnalyses` ADD `PolicyVersionId` int NULL;

ALTER TABLE `ModerationAnalyses` ADD `Recommendation` varchar(16) NULL;

CREATE TABLE `ModerationPolicyVersions` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `FlaggedForReview` tinyint(1) NOT NULL,
    `AutomaticHideEnabled` tinyint(1) NOT NULL,
    `RulesJson` text NOT NULL,
    PRIMARY KEY (`Id`)
);

INSERT INTO `ModerationPolicyVersions` (`Id`, `AutomaticHideEnabled`, `FlaggedForReview`, `RulesJson`)
VALUES (1, FALSE, TRUE, '{}');
SELECT ROW_COUNT();


UPDATE `ModerationAnalyses` SET `PolicyVersionId` = 1;

ALTER TABLE `ModerationAnalyses` MODIFY `PolicyVersionId` int NOT NULL;

CREATE INDEX `IX_ModerationAnalyses_CaseId` ON `ModerationAnalyses` (`CaseId`);

CREATE INDEX `IX_ModerationAnalyses_PolicyVersionId` ON `ModerationAnalyses` (`PolicyVersionId`);

CREATE UNIQUE INDEX `UX_ModerationAnalyses_ContentRevision` ON `ModerationAnalyses` (`ContentType`, `ContentId`, `Revision`, `PolicyVersionId`);

ALTER TABLE `ModerationAnalyses` ADD CONSTRAINT `FK_ModerationAnalyses_ModerationCases_CaseId` FOREIGN KEY (`CaseId`) REFERENCES `ModerationCases` (`Id`) ON DELETE RESTRICT;

ALTER TABLE `ModerationAnalyses` ADD CONSTRAINT `FK_ModerationAnalyses_ModerationPolicyVersions_PolicyVersionId` FOREIGN KEY (`PolicyVersionId`) REFERENCES `ModerationPolicyVersions` (`Id`) ON DELETE RESTRICT;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125045637_ApplyTextModerationPolicies', '10.0.15');

COMMIT;
