START TRANSACTION;
ALTER TABLE `ModerationDecisions` ADD `AutomaticCategory` varchar(128) NULL;

ALTER TABLE `ModerationDecisions` ADD `AutomaticModel` varchar(128) NULL;

ALTER TABLE `ModerationDecisions` ADD `AutomaticPolicyVersionId` int NULL;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261203091630_RecordAutomaticModerationDecisionAttribution', '10.0.15');

COMMIT;
