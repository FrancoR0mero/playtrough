using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionMetricsHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "GraceUntil",
                table: "SubscriptionStateHistory",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RefundedAmount",
                table: "PaymentRecords",
                type: "decimal(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "SubscriptionPaymentRefunds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PaymentRecordId = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPaymentRefunds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionPaymentRefunds_PaymentRecords_PaymentRecordId",
                        column: x => x.PaymentRecordId,
                        principalTable: "PaymentRecords",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionStateHistory_RecordedAt",
                table: "SubscriptionStateHistory",
                column: "RecordedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionStateHistory_SubscriptionId_RecordedAt_Id",
                table: "SubscriptionStateHistory",
                columns: new[] { "SubscriptionId", "RecordedAt", "Id" });

            migrationBuilder.DropIndex(
                name: "IX_SubscriptionStateHistory_SubscriptionId_Id",
                table: "SubscriptionStateHistory");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_ApprovedAt",
                table: "PaymentRecords",
                column: "ApprovedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPaymentRefunds_PaymentRecordId",
                table: "SubscriptionPaymentRefunds",
                column: "PaymentRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPaymentRefunds_RecordedAt",
                table: "SubscriptionPaymentRefunds",
                column: "RecordedAt");

            migrationBuilder.Sql("""
                UPDATE PaymentRecords
                SET RefundedAmount = Amount
                WHERE Status IN ('refunded', 'charged_back');

                INSERT INTO SubscriptionPaymentRefunds (PaymentRecordId, Amount, RecordedAt)
                SELECT Id, Amount, COALESCE(ProviderUpdatedAt, ApprovedAt, UTC_TIMESTAMP(6))
                FROM PaymentRecords
                WHERE RefundedAmount > 0;
                """);

            migrationBuilder.Sql("""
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
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM SubscriptionStateHistory WHERE Reason = 'report_baseline';");

            migrationBuilder.DropTable(
                name: "SubscriptionPaymentRefunds");

            migrationBuilder.DropIndex(
                name: "IX_SubscriptionStateHistory_RecordedAt",
                table: "SubscriptionStateHistory");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionStateHistory_SubscriptionId_Id",
                table: "SubscriptionStateHistory",
                columns: new[] { "SubscriptionId", "Id" });

            migrationBuilder.DropIndex(
                name: "IX_SubscriptionStateHistory_SubscriptionId_RecordedAt_Id",
                table: "SubscriptionStateHistory");

            migrationBuilder.DropIndex(
                name: "IX_PaymentRecords_ApprovedAt",
                table: "PaymentRecords");

            migrationBuilder.DropColumn(
                name: "GraceUntil",
                table: "SubscriptionStateHistory");

            migrationBuilder.DropColumn(
                name: "RefundedAmount",
                table: "PaymentRecords");

        }
    }
}
