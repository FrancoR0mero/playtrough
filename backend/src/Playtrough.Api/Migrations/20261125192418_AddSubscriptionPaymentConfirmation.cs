using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionPaymentConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CurrentPeriodStart",
                table: "UserSubscriptions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ExternalVersion",
                table: "UserSubscriptions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconcileAt",
                table: "UserSubscriptions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    SubscriptionId = table.Column<long>(type: "bigint", nullable: false),
                    Provider = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ExternalPaymentId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    ExternalInvoiceId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    ApprovedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PeriodEnd = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentRecords_UserSubscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "UserSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PaymentWebhookReceipts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Topic = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    EventId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    ResourceId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentWebhookReceipts", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "SubscriptionStateHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    SubscriptionId = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    PreviousStatus = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    PaidThrough = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RecordedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionStateHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionStateHistory_UserSubscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "UserSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_Provider_NextReconcileAt_Id",
                table: "UserSubscriptions",
                columns: new[] { "Provider", "NextReconcileAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_Provider_ExternalInvoiceId",
                table: "PaymentRecords",
                columns: new[] { "Provider", "ExternalInvoiceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_Provider_ExternalPaymentId",
                table: "PaymentRecords",
                columns: new[] { "Provider", "ExternalPaymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_SubscriptionId_ApprovedAt_Id",
                table: "PaymentRecords",
                columns: new[] { "SubscriptionId", "ApprovedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentWebhookReceipts_Topic_EventId_ResourceId",
                table: "PaymentWebhookReceipts",
                columns: new[] { "Topic", "EventId", "ResourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionStateHistory_SubscriptionId_Id",
                table: "SubscriptionStateHistory",
                columns: new[] { "SubscriptionId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentRecords");

            migrationBuilder.DropTable(
                name: "PaymentWebhookReceipts");

            migrationBuilder.DropTable(
                name: "SubscriptionStateHistory");

            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_Provider_NextReconcileAt_Id",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "CurrentPeriodStart",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "ExternalVersion",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "NextReconcileAt",
                table: "UserSubscriptions");
        }
    }
}
