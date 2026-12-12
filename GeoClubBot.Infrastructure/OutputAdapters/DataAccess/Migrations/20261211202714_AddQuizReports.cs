using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211202714_AddQuizReports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AiQuizReports",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ChunkId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RoundId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                ByAdmin = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ReportedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DismissedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiQuizReports", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AiQuizRetiredQuestions",
            columns: table => new
            {
                ChunkId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RetiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RetiredByUserId = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                Reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiQuizRetiredQuestions", x => new { x.ChunkId, x.Kind });
            });

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizReports_ChunkId_Kind_UserId",
            table: "AiQuizReports",
            columns: new[] { "ChunkId", "Kind", "UserId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizReports_ReportedAtUtc",
            table: "AiQuizReports",
            column: "ReportedAtUtc");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AiQuizReports");

        migrationBuilder.DropTable(
            name: "AiQuizRetiredQuestions");
    }
}
