START TRANSACTION;
CREATE TABLE `UserSubscriptions` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `UserId` int NOT NULL,
    `PlanId` int NOT NULL,
    `Status` varchar(16) NOT NULL,
    `PaidThrough` datetime(6) NULL,
    `GraceUntil` datetime(6) NULL,
    `NextRenewalAt` datetime(6) NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_UserSubscriptions_SubscriptionPlans_PlanId` FOREIGN KEY (`PlanId`) REFERENCES `SubscriptionPlans` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_UserSubscriptions_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_UserSubscriptions_PlanId` ON `UserSubscriptions` (`PlanId`);

CREATE INDEX `IX_UserSubscriptions_UserId_Id` ON `UserSubscriptions` (`UserId`, `Id`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125184440_AddUserSubscriptionStatus', '10.0.15');

COMMIT;
