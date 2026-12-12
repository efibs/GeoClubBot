using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211202126_AddQuizAnswerStreaks : Migration
{
    /// <summary>
    /// Works out every saved guess's run of right answers (#587), so members keep the streaks they had:
    /// each wrong guess starts a new group, and a right guess's run is its place in its group, less the
    /// wrong guess that opened it. Public so a test runs it against real rows.
    /// </summary>
    public const string BackfillStreaksSql = """
        UPDATE "AiQuizGuesses" AS guess
        SET "Streak" = runs."Streak"
        FROM (
            SELECT "RoundId", "UserId",
                   CASE WHEN "Correct"
                        THEN ROW_NUMBER() OVER (PARTITION BY "UserId", "Group" ORDER BY "AnsweredAtUtc", "RoundId")
                             - CASE WHEN "Group" > 0 THEN 1 ELSE 0 END
                        ELSE 0 END AS "Streak"
            FROM (
                SELECT "RoundId", "UserId", "Correct", "AnsweredAtUtc",
                       SUM(CASE WHEN "Correct" THEN 0 ELSE 1 END)
                           OVER (PARTITION BY "UserId" ORDER BY "AnsweredAtUtc", "RoundId" ROWS UNBOUNDED PRECEDING) AS "Group"
                FROM "AiQuizGuesses"
            ) AS grouped
        ) AS runs
        WHERE guess."RoundId" = runs."RoundId" AND guess."UserId" = runs."UserId";
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "BonusPoints",
            table: "AiQuizGuesses",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "Streak",
            table: "AiQuizGuesses",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateIndex(
            name: "IX_AiQuizGuesses_UserId_AnsweredAtUtc",
            table: "AiQuizGuesses",
            columns: new[] { "UserId", "AnsweredAtUtc" });

        migrationBuilder.Sql(BackfillStreaksSql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_AiQuizGuesses_UserId_AnsweredAtUtc",
            table: "AiQuizGuesses");

        migrationBuilder.DropColumn(
            name: "BonusPoints",
            table: "AiQuizGuesses");

        migrationBuilder.DropColumn(
            name: "Streak",
            table: "AiQuizGuesses");
    }
}
