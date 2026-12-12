using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211204126_AddQuizWrongAnswerNotes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<string>>(
            name: "OptionNotes",
            table: "AiQuizRounds",
            type: "text[]",
            nullable: false,
            defaultValueSql: "'{}'::text[]");

        migrationBuilder.AddColumn<List<string>>(
            name: "DecoyNotes",
            table: "AiQuizItemQuestions",
            type: "text[]",
            nullable: false,
            defaultValueSql: "'{}'::text[]");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "OptionNotes",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "DecoyNotes",
            table: "AiQuizItemQuestions");
    }
}
