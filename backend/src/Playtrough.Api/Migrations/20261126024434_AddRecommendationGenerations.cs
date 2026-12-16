using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Playtrough.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRecommendationGenerations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RecommendationGenerations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    OperationId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ContextVersion = table.Column<int>(type: "int", nullable: false),
                    ContextHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Model = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false),
                    PromptVersion = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    LimitedContext = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendationGenerations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecommendationGenerations_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "RecommendationItems",
                columns: table => new
                {
                    GenerationId = table.Column<long>(type: "bigint", nullable: false),
                    GameId = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "varchar(240)", maxLength: 240, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendationItems", x => new { x.GenerationId, x.GameId });
                    table.ForeignKey(
                        name: "FK_RecommendationItems_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RecommendationItems_RecommendationGenerations_GenerationId",
                        column: x => x.GenerationId,
                        principalTable: "RecommendationGenerations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationGenerations_UserId_CreatedAt_Id",
                table: "RecommendationGenerations",
                columns: new[] { "UserId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationGenerations_UserId_OperationId",
                table: "RecommendationGenerations",
                columns: new[] { "UserId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItems_GameId",
                table: "RecommendationItems",
                column: "GameId");

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItems_GenerationId_Position",
                table: "RecommendationItems",
                columns: new[] { "GenerationId", "Position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecommendationItems");

            migrationBuilder.DropTable(
                name: "RecommendationGenerations");
        }
    }
}
