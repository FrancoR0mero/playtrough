START TRANSACTION;
ALTER TABLE `SubscriptionStateHistory` ADD `GraceUntil` datetime(6) NULL;

ALTER TABLE `PaymentRecords` ADD `RefundedAmount` decimal(12,2) NOT NULL DEFAULT 0.0;

CREATE TABLE `SubscriptionPaymentRefunds` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `PaymentRecordId` bigint NOT NULL,
    `Amount` decimal(12,2) NOT NULL,
    `RecordedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_SubscriptionPaymentRefunds_PaymentRecords_PaymentRecordId` FOREIGN KEY (`PaymentRecordId`) REFERENCES `PaymentRecords` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_SubscriptionStateHistory_RecordedAt` ON `SubscriptionStateHistory` (`RecordedAt`);

CREATE INDEX `IX_SubscriptionStateHistory_SubscriptionId_RecordedAt_Id` ON `SubscriptionStateHistory` (`SubscriptionId`, `RecordedAt`, `Id`);

DROP INDEX IX_SubscriptionStateHistory_SubscriptionId_Id ON SubscriptionStateHistory;

CREATE INDEX `IX_PaymentRecords_ApprovedAt` ON `PaymentRecords` (`ApprovedAt`);

CREATE INDEX `IX_SubscriptionPaymentRefunds_PaymentRecordId` ON `SubscriptionPaymentRefunds` (`PaymentRecordId`);

CREATE INDEX `IX_SubscriptionPaymentRefunds_RecordedAt` ON `SubscriptionPaymentRefunds` (`RecordedAt`);

UPDATE PaymentRecords
SET RefundedAmount = Amount
WHERE Status IN ('refunded', 'charged_back');

INSERT INTO SubscriptionPaymentRefunds (PaymentRecordId, Amount, RecordedAt)
SELECT Id, Amount, COALESCE(ProviderUpdatedAt, ApprovedAt, UTC_TIMESTAMP(6))
FROM PaymentRecords
WHERE RefundedAmount > 0;

UPDATE SubscriptionStateHistory history
JOIN UserSubscriptions subscription ON subscription.Id = history.SubscriptionId
LEFT JOIN SubscriptionStateHistory later ON later.SubscriptionId = history.SubscriptionId
    AND (later.RecordedAt > history.RecordedAt
        OR (later.RecordedAt = history.RecordedAt AND later.Id > history.Id))
    AND later.Reason <> 'expiration'
SET history.GraceUntil = subscription.GraceUntil
WHERE history.Status = 'PastDue' AND later.Id IS NULL
    AND history.PaidThrough = subscription.PaidThrough AND subscription.GraceUntil IS NOT NULL;

INSERT INTO SubscriptionStateHistory
    (SubscriptionId, Reason, PreviousStatus, Status, PaidThrough, GraceUntil, RecordedAt)
SELECT subscription.Id, 'report_baseline', subscription.Status, subscription.Status,
    subscription.PaidThrough, subscription.GraceUntil,
    GREATEST(COALESCE(subscription.CurrentPeriodStart, UTC_TIMESTAMP(6)), UTC_TIMESTAMP(6))
FROM UserSubscriptions subscription
JOIN SubscriptionPlans plan ON plan.Id = subscription.PlanId
LEFT JOIN SubscriptionStateHistory history ON history.SubscriptionId = subscription.Id
WHERE history.Id IS NULL AND plan.Code = 'Premium' AND subscription.PaidThrough IS NOT NULL
    AND subscription.Status IN ('Active', 'Canceled', 'PastDue');

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126062738_AddSubscriptionMetricsHistory', '10.0.15');

COMMIT;
