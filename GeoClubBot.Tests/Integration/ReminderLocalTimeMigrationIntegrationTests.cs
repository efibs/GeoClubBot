using FluentAssertions;
using Infrastructure.OutputAdapters.DataAccess;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using NSubstitute;
using UseCases.UseCases.DailyMissionReminder;
using Xunit;
using DomainReminder = Entities.DailyMissionReminder;

namespace GeoClubBot.Tests.Integration;

/// <summary>
/// The migration that turns reminders stored as a UTC time into a local time and its zone (#634), run over
/// reminders that exist already: each must go on firing at the moment it fired before.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReminderLocalTimeMigrationIntegrationTests(PostgresFixture fixture)
{
    private const string MigrationBefore = "20261211225438_AddQuizPractice";

    [Theory]
    [InlineData("Europe/Berlin", "Europe/Berlin")]
    [InlineData("America/New_York", "America/New_York")]
    [InlineData("Asia/Calcutta", "Asia/Calcutta")] // the old name some browsers still send
    [InlineData("Pacific/Kiritimati", "Pacific/Kiritimati")]
    [InlineData(null, null)]
    [InlineData("W. Europe Standard Time", null)] // .NET reads it, PostgreSQL does not
    public async Task Existing_reminders_keep_their_moment(string? zoneBefore, string? zoneAfter)
    {
        await using var db = await CreateDatabaseAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(MigrationBefore);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        TimeOnly[] times = [new(0, 0), new(4, 45), new(12, 30), new(23, 30)];
        foreach (var time in times)
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "DailyMissionReminders"
                    ("Id", "DiscordUserId", "ReminderTimeUtc", "TimeZoneId", "CustomMessage", "LastSentDateUtc")
                VALUES ({Guid.NewGuid()}, 1, {time}, {zoneBefore}, {time.ToString("HH:mm")}, {today})
                """);
        }

        await migrator.MigrateAsync();
        var reminders = await ReadAsync(db);

        reminders.Should().HaveCount(times.Length);
        foreach (var (reminder, time) in reminders.Zip(times))
        {
            var firesAt = new DateTimeOffset(today.ToDateTime(time), TimeSpan.Zero);

            reminder.TimeZoneId.Should().Be(zoneAfter);
            ReminderSchedule.FindDue(reminder, firesAt).Should().BeNull("it was already sent today, before the upgrade");
            ReminderSchedule.FindMissed(reminder, new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 59)), TimeSpan.Zero))
                .Should().BeNull("the catch-up after the upgrade must not send it again");

            reminder.UpdateSchedule(reminder.LocalTime, reminder.TimeZoneId, null);
            ReminderSchedule.FindDue(reminder, firesAt).Should().NotBeNull($"{time} UTC is when it fired before the upgrade");
        }
    }

    [Fact]
    public async Task A_restart_does_not_convert_again_and_a_rollback_restores_utc()
    {
        await using var db = await CreateDatabaseAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(MigrationBefore);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "DailyMissionReminders" ("Id", "DiscordUserId", "ReminderTimeUtc", "TimeZoneId")
            VALUES ({Guid.NewGuid()}, 1, {new TimeOnly(12, 30)}, 'Asia/Kolkata')
            """);

        await migrator.MigrateAsync();
        await migrator.MigrateAsync();

        (await ReadAsync(db)).Should().ContainSingle().Which.LocalTime.Should().Be(new TimeOnly(18, 0));

        await migrator.MigrateAsync(MigrationBefore);

        (await db.Database.SqlQuery<TimeOnly>($"""SELECT "ReminderTimeUtc" AS "Value" FROM "DailyMissionReminders" """).SingleAsync())
            .Should().Be(new TimeOnly(12, 30));
    }

    // In the order they were seeded: the message holds the UTC time each was stored with.
    private static Task<List<DomainReminder>> ReadAsync(GeoClubBotDbContext db) =>
        db.DailyMissionReminders.AsNoTracking().OrderBy(r => r.CustomMessage).ToListAsync();

    /// <summary>A database of its own in the shared container, so migrating backwards touches no other test's.</summary>
    private async Task<GeoClubBotDbContext> CreateDatabaseAsync()
    {
        var name = $"migration_{Guid.NewGuid():N}";

        await using (var admin = new NpgsqlConnection(fixture.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        var options = new DbContextOptionsBuilder<GeoClubBotDbContext>().UseNpgsql(connection).Options;
        return new GeoClubBotDbContext(options, Substitute.For<IMediator>());
    }
}
