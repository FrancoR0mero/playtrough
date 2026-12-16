START TRANSACTION;
DROP INDEX IX_PaymentRecords_Provider_ExternalInvoiceId ON PaymentRecords;

ALTER TABLE `UserSubscriptions` ADD `CancellationLeaseId` char(36) NULL;

ALTER TABLE `UserSubscriptions` ADD `CancellationRetryAt` datetime(6) NULL;

ALTER TABLE `UserSubscriptions` ADD `CancellationStatus` varchar(16) NULL;

ALTER TABLE `PaymentRecords` MODIFY `ApprovedAt` datetime(6) NULL;

ALTER TABLE `PaymentRecords` ADD `ProviderUpdatedAt` datetime(6) NULL;

CREATE INDEX `IX_UserSubscriptions_CancellationStatus_CancellationRetryAt_Id` ON `UserSubscriptions` (`CancellationStatus`, `CancellationRetryAt`, `Id`);

CREATE INDEX `IX_UserSubscriptions_Status_PaidThrough_Id` ON `UserSubscriptions` (`Status`, `PaidThrough`, `Id`);

CREATE INDEX `IX_PaymentRecords_Provider_ExternalInvoiceId` ON `PaymentRecords` (`Provider`, `ExternalInvoiceId`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125195124_AddSubscriptionCancellationAndLifecycle', '10.0.15');

COMMIT;
