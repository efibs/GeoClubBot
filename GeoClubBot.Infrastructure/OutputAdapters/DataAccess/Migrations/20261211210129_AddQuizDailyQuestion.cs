using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211210129_AddQuizDailyQuestion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "DailyDate",
            table: "AiQuizRounds",
            type: "date",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizRounds_DailyDate",
            table: "AiQuizRounds",
            column: "DailyDate",
            unique: true,
            filter: "\"DailyDate\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_AiQuizRounds_DailyDate",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "DailyDate",
            table: "AiQuizRounds");
    }
}
