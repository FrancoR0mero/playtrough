using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CheckoutOwnerId",
                table: "UserSubscriptions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalStatus",
                table: "UserSubscriptions",
                type: "varchar(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalSubscriptionId",
                table: "UserSubscriptions",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "UserSubscriptions",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SubscriptionOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "char(36)", nullable: false),
                    PayerEmail = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LeaseId = table.Column<Guid>(type: "char(36)", nullable: true),
                    RetryAfter = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CheckoutUrl = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionOperations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionOperations_UserSubscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "UserSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_CheckoutOwnerId",
                table: "UserSubscriptions",
                column: "CheckoutOwnerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSubscriptions_Provider_ExternalSubscriptionId",
                table: "UserSubscriptions",
                columns: new[] { "Provider", "ExternalSubscriptionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionOperations_SubscriptionId",
                table: "SubscriptionOperations",
                column: "SubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionOperations_UserId_IdempotencyKey",
                table: "SubscriptionOperations",
                columns: new[] { "UserId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubscriptionOperations");

            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_CheckoutOwnerId",
                table: "UserSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_UserSubscriptions_Provider_ExternalSubscriptionId",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "CheckoutOwnerId",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "ExternalStatus",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "ExternalSubscriptionId",
                table: "UserSubscriptions");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "UserSubscriptions");
        }
    }
}
