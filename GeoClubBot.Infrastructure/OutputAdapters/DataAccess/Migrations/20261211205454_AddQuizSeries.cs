using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211205454_AddQuizSeries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsQueued",
            table: "AiQuizRounds",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "SeriesId",
            table: "AiQuizRounds",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "SeriesPosition",
            table: "AiQuizRounds",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "SeriesSize",
            table: "AiQuizRounds",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "AiQuizSeries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ChannelId = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                AskedByUserId = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                QuestionCount = table.Column<int>(type: "integer", nullable: false),
                QuestionSeconds = table.Column<int>(type: "integer", nullable: false),
                StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                EndedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StoppedByUserId = table.Column<decimal>(type: "numeric(20,0)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AiQuizSeries", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizRounds_SeriesId_SeriesPosition",
            table: "AiQuizRounds",
            columns: new[] { "SeriesId", "SeriesPosition" });

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizSeries_EndedAtUtc",
            table: "AiQuizSeries",
            column: "EndedAtUtc");

        migrationBuilder.AddForeignKey(
            name: "FK_AiQuizRounds_AiQuizSeries_SeriesId",
            table: "AiQuizRounds",
            column: "SeriesId",
            principalTable: "AiQuizSeries",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_AiQuizRounds_AiQuizSeries_SeriesId",
            table: "AiQuizRounds");

        migrationBuilder.DropTable(
            name: "AiQuizSeries");

        migrationBuilder.DropIndex(
            name: "IX_AiQuizRounds_SeriesId_SeriesPosition",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "IsQueued",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "SeriesId",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "SeriesPosition",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "SeriesSize",
            table: "AiQuizRounds");
    }
}
