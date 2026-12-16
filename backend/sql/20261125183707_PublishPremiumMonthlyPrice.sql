START TRANSACTION;
DO LAST_INSERT_ID(0);

INSERT INTO `SubscriptionPlans` (`Code`, `Version`, `Price`, `Currency`, `Interval`, `IsActive`)
SELECT plan.`Code`, 2, 8500.00, plan.`Currency`, plan.`Interval`, plan.`IsActive`
FROM `SubscriptionPlans` AS plan
WHERE plan.`Code` = 'Premium' AND plan.`Version` = 1 AND plan.`Price` IS NULL
  AND plan.`Currency` = 'ARS' AND plan.`Interval` = 'Month' AND plan.`IsActive` = TRUE
  AND NOT EXISTS (
      SELECT 1 FROM `SubscriptionPlans` AS newer
      WHERE newer.`Code` = plan.`Code` AND newer.`Version` > plan.`Version`
  );

INSERT INTO `PlanBenefits` (`PlanId`, `Key`, `Value`)
SELECT LAST_INSERT_ID(), benefit.`Key`, benefit.`Value`
FROM `PlanBenefits` AS benefit
INNER JOIN `SubscriptionPlans` AS plan ON plan.`Id` = benefit.`PlanId`
WHERE plan.`Code` = 'Premium' AND plan.`Version` = 1 AND LAST_INSERT_ID() <> 0;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125183707_PublishPremiumMonthlyPrice', '10.0.15');

COMMIT;
