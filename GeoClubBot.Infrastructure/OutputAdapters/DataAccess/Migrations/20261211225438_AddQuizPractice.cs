using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211225438_AddQuizPractice : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "PracticeUserId",
            table: "AiQuizRounds",
            type: "numeric(20,0)",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AiQuizPracticeCards",
            columns: table => new
            {
                UserId = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                ChunkId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Step = table.Column<int>(type: "integer", nullable: false),
                DueAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LearntAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Country = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiQuizPracticeCards", x => new { x.UserId, x.ChunkId, x.Kind });
            });

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizRounds_PracticeUserId",
            table: "AiQuizRounds",
            column: "PracticeUserId",
            filter: "\"PracticeUserId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizPracticeCards_UserId_LearntAtUtc_DueAtUtc",
            table: "AiQuizPracticeCards",
            columns: new[] { "UserId", "LearntAtUtc", "DueAtUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AiQuizPracticeCards");

        migrationBuilder.DropIndex(
            name: "IX_AiQuizRounds_PracticeUserId",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "PracticeUserId",
            table: "AiQuizRounds");
    }
}
