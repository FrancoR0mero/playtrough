START TRANSACTION;
CREATE TABLE `SubscriptionPlans` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Code` varchar(16) NOT NULL,
    `Version` int NOT NULL,
    `Price` decimal(12,2) NULL,
    `Currency` varchar(3) NOT NULL,
    `Interval` varchar(16) NULL,
    `IsActive` tinyint(1) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `CK_SubscriptionPlans_Terms` CHECK ((`Code` = 'Free' AND `Price` IS NOT NULL AND `Price` = 0 AND `Interval` IS NULL)
OR (`Code` = 'Premium' AND `Interval` IS NOT NULL AND `Interval` = 'Month' AND (`Price` IS NULL OR `Price` > 0))),
    CONSTRAINT `CK_SubscriptionPlans_Version` CHECK (`Version` > 0)
);

CREATE TABLE `PlanBenefits` (
    `PlanId` int NOT NULL,
    `Key` varchar(64) NOT NULL,
    `Value` int NOT NULL,
    PRIMARY KEY (`PlanId`, `Key`),
    CONSTRAINT `CK_PlanBenefits_Value` CHECK (`Value` >= 0),
    CONSTRAINT `FK_PlanBenefits_SubscriptionPlans_PlanId` FOREIGN KEY (`PlanId`) REFERENCES `SubscriptionPlans` (`Id`) ON DELETE RESTRICT
);

INSERT INTO `SubscriptionPlans` (`Id`, `Code`, `Currency`, `Interval`, `IsActive`, `Price`, `Version`)
VALUES (1, 'Free', 'ARS', NULL, TRUE, 0.0, 1);
SELECT ROW_COUNT();

INSERT INTO `SubscriptionPlans` (`Id`, `Code`, `Currency`, `Interval`, `IsActive`, `Price`, `Version`)
VALUES (2, 'Premium', 'ARS', 'Month', TRUE, NULL, 1);
SELECT ROW_COUNT();


INSERT INTO `PlanBenefits` (`Key`, `PlanId`, `Value`)
VALUES ('recommendationsPerDay', 1, 3);
SELECT ROW_COUNT();

INSERT INTO `PlanBenefits` (`Key`, `PlanId`, `Value`)
VALUES ('recommendationsPerDay', 2, 15);
SELECT ROW_COUNT();


CREATE UNIQUE INDEX `IX_SubscriptionPlans_Code_Version` ON `SubscriptionPlans` (`Code`, `Version`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125182456_AddSubscriptionPlanCatalog', '10.0.15');

COMMIT;
