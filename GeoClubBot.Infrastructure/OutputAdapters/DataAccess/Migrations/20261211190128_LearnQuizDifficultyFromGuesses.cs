using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211190128_LearnQuizDifficultyFromGuesses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Guesses",
            table: "AiQuizItemQuestions",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "RatedDifficulty",
            table: "AiQuizItemQuestions",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "RightGuesses",
            table: "AiQuizItemQuestions",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        // Every rating so far is the model's own: nothing has been learned from guesses yet.
        migrationBuilder.Sql("""UPDATE "AiQuizItemQuestions" SET "RatedDifficulty" = "Difficulty";""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Guesses",
            table: "AiQuizItemQuestions");

        migrationBuilder.DropColumn(
            name: "RatedDifficulty",
            table: "AiQuizItemQuestions");

        migrationBuilder.DropColumn(
            name: "RightGuesses",
            table: "AiQuizItemQuestions");
    }
}
