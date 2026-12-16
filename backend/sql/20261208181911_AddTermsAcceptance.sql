START TRANSACTION;
CREATE TABLE `TermsAcceptances` (
    `UserId` int NOT NULL,
    `Version` varchar(64) NOT NULL,
    `AcceptedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`UserId`, `Version`),
    CONSTRAINT `FK_TermsAcceptances_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE CASCADE
);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261208181911_AddTermsAcceptance', '10.0.15');

COMMIT;
