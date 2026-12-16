START TRANSACTION;
ALTER TABLE `RecommendationItems` ADD `IsHelpful` tinyint(1) NULL;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261130084840_AddRecommendationFeedback', '10.0.15');

COMMIT;

