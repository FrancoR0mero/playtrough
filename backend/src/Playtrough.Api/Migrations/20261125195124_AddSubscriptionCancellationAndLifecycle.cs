using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionCancellationAndLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentRecords_Provider_ExternalInvoiceId",
                table: "PaymentRecords");

            migrationBuilder.AddColumn<Guid>(
                name: "CancellationLeaseId",
                table: "UserSubscriptions",
                type: "char(36)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancellationRetryAt",
                table: "UserSubscriptions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancellationStatus",
                table: "UserSubscriptions",
                type: "varchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "ApprovedAt",
                table: "PaymentRecords",
                type: "datetime(6)",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "datetime(6)");

            migrationBuilder.AddColumn<DateTime>(
                name: "ProviderUpdatedAt",
                table: "PaymentRecords",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_CancellationStatus_CancellationRetryAt_Id",
                table: "UserSubscriptions",
                columns: new[] { "CancellationStatus", "CancellationRetryAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_Status_PaidThrough_Id",
                table: "UserSubscriptions",
                columns: new[] { "Status", "PaidThrough", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_Provider_ExternalInvoiceId",
                table: "PaymentRecords",
                columns: new[] { "Provider", "ExternalInvoiceId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_CancellationStatus_CancellationRetryAt_Id",
                table: "UserSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_Status_PaidThrough_Id",
                table: "UserSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_PaymentRecords_Provider_ExternalInvoiceId",
                table: "PaymentRecords");

            migrationBuilder.DropColumn(
                name: "CancellationLeaseId",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "CancellationRetryAt",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "CancellationStatus",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "ProviderUpdatedAt",
                table: "PaymentRecords");

            migrationBuilder.AlterColumn<DateTime>(
                name: "ApprovedAt",
                table: "PaymentRecords",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "datetime(6)",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_Provider_ExternalInvoiceId",
                table: "PaymentRecords",
                columns: new[] { "Provider", "ExternalInvoiceId" },
                unique: true);
        }
    }
}
