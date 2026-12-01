using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nodus.Api.Migrations
{
    /// <inheritdoc />
    public partial class GenerationsHoursPerWeekResetCodeHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Edited by hand: the free-text TimeCommitment is converted, not dropped with its data.
            // "5 hrs/week" -> 5; no number or 0 -> 5 (the default); capped at 40. The same rule the generate request used for the free text.
            migrationBuilder.AddColumn<int>(
                name: "HoursPerWeek",
                table: "Roadmaps",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.Sql("""
                UPDATE "Roadmaps"
                SET "HoursPerWeek" = LEAST(COALESCE(NULLIF(substring("TimeCommitment" from '[0-9]{1,9}')::int, 0), 5), 40);
                """);

            migrationBuilder.DropColumn(
                name: "TimeCommitment",
                table: "Roadmaps");

            // Plain-text reset codes are dropped, not converted: they live 15 minutes, a user just asks for a new one.
            migrationBuilder.DropColumn(
                name: "PasswordResetCode",
                table: "Users");

            migrationBuilder.AddColumn<string>(
                name: "PasswordResetCodeHash",
                table: "Users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PasswordResetFailedAttempts",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "Generations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    GoalPrompt = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    KnowledgeLevel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    HoursPerWeek = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RoadmapId = table.Column<Guid>(type: "uuid", nullable: true),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    InputTokens = table.Column<int>(type: "integer", nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Generations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Generations_Roadmaps_RoadmapId",
                        column: x => x.RoadmapId,
                        principalTable: "Roadmaps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Generations_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Generations_RoadmapId",
                table: "Generations",
                column: "RoadmapId");

            migrationBuilder.CreateIndex(
                name: "IX_Generations_UserId_Active",
                table: "Generations",
                column: "UserId",
                unique: true,
                filter: "\"Status\" IN ('Queued', 'Generating')");

            migrationBuilder.CreateIndex(
                name: "IX_Generations_UserId_CreatedAt",
                table: "Generations",
                columns: new[] { "UserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Generations");

            migrationBuilder.DropColumn(
                name: "PasswordResetCodeHash",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PasswordResetFailedAttempts",
                table: "Users");

            migrationBuilder.AddColumn<string>(
                name: "PasswordResetCode",
                table: "Users",
                type: "character(6)",
                fixedLength: true,
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TimeCommitment",
                table: "Roadmaps",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""
                UPDATE "Roadmaps" SET "TimeCommitment" = "HoursPerWeek" || ' h/week';
                """);

            migrationBuilder.DropColumn(
                name: "HoursPerWeek",
                table: "Roadmaps");
        }
    }
}
