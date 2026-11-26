START TRANSACTION;
INSERT INTO `PlanBenefits` (`PlanId`, `Key`, `Value`)
SELECT plan.`Id`, 'activityComparison', 1
FROM `SubscriptionPlans` AS plan
WHERE plan.`Code` = 'Premium'
  AND NOT EXISTS (
      SELECT 1 FROM `PlanBenefits` AS benefit
      WHERE benefit.`PlanId` = plan.`Id` AND benefit.`Key` = 'activityComparison'
  );

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261126151254_AddPremiumActivityComparisonBenefit', '10.0.15');

COMMIT;
