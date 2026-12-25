using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.OutputAdapters.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261225132657_StoreRemindersInLocalTime : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DailyMissionReminders_ReminderTimeUtc_LastSentDateUtc",
            table: "DailyMissionReminders");

        migrationBuilder.RenameColumn(
            name: "ReminderTimeUtc",
            table: "DailyMissionReminders",
            newName: "LocalTime");

        migrationBuilder.RenameColumn(
            name: "LastSentDateUtc",
            table: "DailyMissionReminders",
            newName: "LastSentLocalDate");

        // The renamed columns still hold UTC. The offset a reminder was added with was never stored, so each
        // is turned into the local time it falls on today: it goes on firing at the very moment it does now,
        // and shows the time the member already sees in their list. Reminders without a time zone were always
        // UTC and stay as they are.
        migrationBuilder.Sql(
            """
            UPDATE "DailyMissionReminders" AS r
            SET "LocalTime" =
                    (((now() AT TIME ZONE 'UTC')::date + r."LocalTime") AT TIME ZONE 'UTC' AT TIME ZONE r."TimeZoneId")::time,
                "LastSentLocalDate" =
                    ((r."LastSentLocalDate" + r."LocalTime") AT TIME ZONE 'UTC' AT TIME ZONE r."TimeZoneId")::date
            WHERE EXISTS (SELECT 1 FROM pg_timezone_names AS z WHERE lower(z.name) = lower(r."TimeZoneId"));
            """);

        // A zone PostgreSQL does not know (an id only .NET reads) can't be converted here, and leaving it
        // would read the UTC time as a local one. Such a reminder keeps its moment as a plain UTC reminder.
        migrationBuilder.Sql(
            """
            UPDATE "DailyMissionReminders" AS r
            SET "TimeZoneId" = NULL
            WHERE NOT EXISTS (SELECT 1 FROM pg_timezone_names AS z WHERE lower(z.name) = lower(r."TimeZoneId"));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            UPDATE "DailyMissionReminders" AS r
            SET "LocalTime" =
                    (((now() AT TIME ZONE r."TimeZoneId")::date + r."LocalTime") AT TIME ZONE r."TimeZoneId" AT TIME ZONE 'UTC')::time,
                "LastSentLocalDate" =
                    ((r."LastSentLocalDate" + r."LocalTime") AT TIME ZONE r."TimeZoneId" AT TIME ZONE 'UTC')::date
            WHERE EXISTS (SELECT 1 FROM pg_timezone_names AS z WHERE lower(z.name) = lower(r."TimeZoneId"));
            """);

        migrationBuilder.RenameColumn(
            name: "LocalTime",
            table: "DailyMissionReminders",
            newName: "ReminderTimeUtc");

        migrationBuilder.RenameColumn(
            name: "LastSentLocalDate",
            table: "DailyMissionReminders",
            newName: "LastSentDateUtc");

        migrationBuilder.CreateIndex(
            name: "IX_DailyMissionReminders_ReminderTimeUtc_LastSentDateUtc",
            table: "DailyMissionReminders",
            columns: new[] { "ReminderTimeUtc", "LastSentDateUtc" });
    }
}
