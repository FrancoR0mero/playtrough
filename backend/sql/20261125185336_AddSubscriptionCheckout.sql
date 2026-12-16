START TRANSACTION;
ALTER TABLE `UserSubscriptions` ADD `CheckoutOwnerId` int NULL;

ALTER TABLE `UserSubscriptions` ADD `ExternalStatus` varchar(24) NULL;

ALTER TABLE `UserSubscriptions` ADD `ExternalSubscriptionId` varchar(128) NULL;

ALTER TABLE `UserSubscriptions` ADD `Provider` varchar(32) NULL;

CREATE TABLE `SubscriptionOperations` (
    `Id` char(36) NOT NULL,
    `SubscriptionId` bigint NOT NULL,
    `UserId` int NOT NULL,
    `IdempotencyKey` char(36) NOT NULL,
    `PayerEmail` varchar(256) NOT NULL,
    `Status` varchar(16) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `LeaseId` char(36) NULL,
    `RetryAfter` datetime(6) NULL,
    `CheckoutUrl` varchar(2048) NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_SubscriptionOperations_UserSubscriptions_SubscriptionId` FOREIGN KEY (`SubscriptionId`) REFERENCES `UserSubscriptions` (`Id`) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX `IX_UserSubscriptions_CheckoutOwnerId` ON `UserSubscriptions` (`CheckoutOwnerId`);

CREATE UNIQUE INDEX `IX_UserSubscriptions_Provider_ExternalSubscriptionId` ON `UserSubscriptions` (`Provider`, `ExternalSubscriptionId`);

CREATE UNIQUE INDEX `IX_SubscriptionOperations_SubscriptionId` ON `SubscriptionOperations` (`SubscriptionId`);

CREATE UNIQUE INDEX `IX_SubscriptionOperations_UserId_IdempotencyKey` ON `SubscriptionOperations` (`UserId`, `IdempotencyKey`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125185336_AddSubscriptionCheckout', '10.0.15');

COMMIT;
