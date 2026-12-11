using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261211201656_AddQuizSpeedPoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "SpeedFullSeconds",
            table: "AiQuizRounds",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "SpeedLowestPercent",
            table: "AiQuizRounds",
            type: "integer",
            nullable: false,
            defaultValue: 100);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SpeedFullSeconds",
            table: "AiQuizRounds");

        migrationBuilder.DropColumn(
            name: "SpeedLowestPercent",
            table: "AiQuizRounds");
    }
}
