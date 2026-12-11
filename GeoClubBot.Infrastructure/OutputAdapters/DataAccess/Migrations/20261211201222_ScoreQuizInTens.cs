using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211201222_ScoreQuizInTens : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Points move from 1/2/3 to 10/20/30 (#588); past scores keep their order on the leaderboard.
        migrationBuilder.Sql("""UPDATE "AiQuizGuesses" SET "Points" = "Points" * 10;""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A wrong answer scored nothing before; its cost is dropped rather than divided.
        migrationBuilder.Sql("""UPDATE "AiQuizGuesses" SET "Points" = CASE WHEN "Points" > 0 THEN "Points" / 10 ELSE 0 END;""");
    }
}
