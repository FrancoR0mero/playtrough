START TRANSACTION;
CREATE TABLE `UserSanctions` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `UserId` int NOT NULL,
    `ActorId` int NOT NULL,
    `Kind` varchar(16) NOT NULL,
    `Reason` varchar(500) NOT NULL,
    `StartsAt` datetime(6) NOT NULL,
    `EndsAt` datetime(6) NULL,
    `DecisionId` bigint NULL,
    `ReviewedById` int NULL,
    `ReviewedAt` datetime(6) NULL,
    `ReviewReason` varchar(500) NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_UserSanctions_ModerationDecisions_DecisionId` FOREIGN KEY (`DecisionId`) REFERENCES `ModerationDecisions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_UserSanctions_Users_ActorId` FOREIGN KEY (`ActorId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_UserSanctions_Users_ReviewedById` FOREIGN KEY (`ReviewedById`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_UserSanctions_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE INDEX `IX_UserSanctions_ActorId` ON `UserSanctions` (`ActorId`);

CREATE UNIQUE INDEX `IX_UserSanctions_DecisionId` ON `UserSanctions` (`DecisionId`);

CREATE INDEX `IX_UserSanctions_ReviewedById` ON `UserSanctions` (`ReviewedById`);

CREATE INDEX `IX_UserSanctions_StartsAt_Id` ON `UserSanctions` (`StartsAt`, `Id`);

CREATE INDEX `IX_UserSanctions_UserId_Kind_ReviewedAt_EndsAt` ON `UserSanctions` (`UserId`, `Kind`, `ReviewedAt`, `EndsAt`);

INSERT INTO `UserSanctions` (`UserId`, `ActorId`, `Kind`, `Reason`, `StartsAt`, `DecisionId`)
SELECT c.`ContentOwnerId`, d.`ActorId`, 'Warning',
    'Recibiste una advertencia por incumplir las normas de la comunidad.', d.`CreatedAt`, d.`Id`
FROM `ModerationDecisions` d
JOIN `ModerationCases` c ON c.`Id` = d.`CaseId`
JOIN `Users` u ON u.`Id` = c.`ContentOwnerId`
WHERE d.`Action` = 'Warn';

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261125032947_AddUserSanctions', '10.0.15');

COMMIT;
