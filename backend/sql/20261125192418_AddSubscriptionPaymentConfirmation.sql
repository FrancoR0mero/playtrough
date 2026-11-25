START TRANSACTION;
ALTER TABLE `UserSubscriptions` ADD `CurrentPeriodStart` datetime(6) NULL;

ALTER TABLE `UserSubscriptions` ADD `ExternalVersion` bigint NULL;

ALTER TABLE `UserSubscriptions` ADD `NextReconcileAt` datetime(6) NULL;

CREATE TABLE `PaymentRecords` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `SubscriptionId` bigint NOT NULL,
    `Provider` varchar(32) NOT NULL,
    `ExternalPaymentId` varchar(128) NOT NULL,
    `ExternalInvoiceId` varchar(128) NOT NULL,
    `Status` varchar(24) NOT NULL,
    `Amount` decimal(12,2) NOT NULL,
    `Currency` varchar(3) NOT NULL,
    `ApprovedAt` datetime(6) NOT NULL,
    `PeriodStart` datetime(6) NOT NULL,
    `PeriodEnd` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_PaymentRecords_UserSubscriptions_SubscriptionId` FOREIGN KEY (`SubscriptionId`) REFERENCES `UserSubscriptions` (`Id`) ON DELETE RESTRICT
);

CREATE TABLE `PaymentWebhookReceipts` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `Topic` varchar(32) NOT NULL,
    `EventId` varchar(128) NOT NULL,
    `ResourceId` varchar(128) NOT NULL,
    `ReceivedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`)
);

CREATE TABLE `SubscriptionStateHistory` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `SubscriptionId` bigint NOT NULL,
    `Reason` varchar(32) NOT NULL,
    `PreviousStatus` varchar(16) NOT NULL,
    `Status` varchar(16) NOT NULL,
    `PaidThrough` datetime(6) NULL,
    `RecordedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_SubscriptionStateHistory_UserSubscriptions_SubscriptionId` FOREIGN KEY (`SubscriptionId`) REFERENCES `UserSubscriptions` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_UserSubscriptions_Provider_NextReconcileAt_Id` ON `UserSubscriptions` (`Provider`, `NextReconcileAt`, `Id`);

CREATE UNIQUE INDEX `IX_PaymentRecords_Provider_ExternalInvoiceId` ON `PaymentRecords` (`Provider`, `ExternalInvoiceId`);

CREATE UNIQUE INDEX `IX_PaymentRecords_Provider_ExternalPaymentId` ON `PaymentRecords` (`Provider`, `ExternalPaymentId`);

CREATE INDEX `IX_PaymentRecords_SubscriptionId_ApprovedAt_Id` ON `PaymentRecords` (`SubscriptionId`, `ApprovedAt`, `Id`);

CREATE UNIQUE INDEX `IX_PaymentWebhookReceipts_Topic_EventId_ResourceId` ON `PaymentWebhookReceipts` (`Topic`, `EventId`, `ResourceId`);

CREATE INDEX `IX_SubscriptionStateHistory_SubscriptionId_Id` ON `SubscriptionStateHistory` (`SubscriptionId`, `Id`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125192418_AddSubscriptionPaymentConfirmation', '10.0.15');

COMMIT;
