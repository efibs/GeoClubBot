using FluentAssertions;
using FluentValidation;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.UseCases.DailyMissionReminder;
using Utilities;
using Xunit;
using DomainReminder = Entities.DailyMissionReminder;

namespace GeoClubBot.Tests.Integration.UseCases;

/// <summary>
/// Exercises the daily-mission-reminder use cases (add / remove / clear / list / send-due) through the
/// real MediatR pipeline against the shared Postgres container.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DailyMissionReminderUseCaseIntegrationTests(PostgresFixture fixture)
{
    private static ulong NewDiscordId() => (ulong)Random.Shared.NextInt64(1_000_000_000_000_000L, long.MaxValue);

    private MediatorTestHost CreateHost() => new(fixture.ConnectionString, configurationValues: Configured());

    private static Dictionary<string, string?> Configured() => new()
    {
        ["DailyMissionReminder:Schedule"] = "0 * * ? * * *",
        ["DailyMissionReminder:DefaultMessage"] = "Don't forget to complete {{outstanding_text}}"
    };

    /// <summary>
    /// A host that can run the send-due sweep. The sweep reads every due reminder in the shared
    /// container, not just the test's own — other tests leave unsent reminders at fixed times (e.g.
    /// 20:00) — so it needs a message to render and a DM result for whoever else it reaches.
    /// </summary>
    private MediatorTestHost CreateSendingHost()
    {
        var host = new MediatorTestHost(
            fixture.ConnectionString,
            configurationValues: Configured());
        host.Mock<IDiscordDirectMessageAccess>()
            .SendDirectMessageAsync(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
        return host;
    }

    [Fact]
    public async Task AddReminder_CreatesANewReminder()
    {
        var discordId = NewDiscordId();
        var time = new TimeOnly(8, 30);

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, time, "UTC", "wake up"));

        var reminders = await host.SendAsync(new ListDailyMissionRemindersQuery(discordId));
        reminders.Should().ContainSingle();
        reminders[0].LocalTime.Should().Be(time);
        reminders[0].CustomMessage.Should().Be("wake up");
    }

    [Fact]
    public async Task AddReminder_KeepsTheLocalTimeAndItsTimeZone()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(9, 0), "Europe/Berlin", null));

        var reminder = (await host.SendAsync(new ListDailyMissionRemindersQuery(discordId))).Should().ContainSingle().Which;
        reminder.LocalTime.Should().Be(new TimeOnly(9, 0));
        reminder.TimeZoneId.Should().Be("Europe/Berlin");
    }

    [Fact]
    public async Task AddReminder_KeepsSeparateRemindersForDifferentTimes()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", "first"));
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(9, 15), "UTC", "second"));

        var reminders = await host.SendAsync(new ListDailyMissionRemindersQuery(discordId));
        reminders.Should().HaveCount(2);
        reminders.Select(r => r.LocalTime).Should().Equal(new TimeOnly(8, 0), new TimeOnly(9, 15));
    }

    [Fact]
    public async Task AddReminder_UpdatesInPlace_WhenAddedAtTheSameTime()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", "first"));
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", "second"));

        var reminders = await host.SendAsync(new ListDailyMissionRemindersQuery(discordId));
        reminders.Should().ContainSingle();
        reminders[0].CustomMessage.Should().Be("second");
    }

    [Fact]
    public async Task AddReminder_ReturnsConflict_WhenAtLimit()
    {
        var discordId = NewDiscordId();

        // The default configured limit is 5.
        using var host = new MediatorTestHost(
            fixture.ConnectionString,
            configurationValues: new Dictionary<string, string?>(Configured())
            {
                ["DailyMissionReminder:MaxRemindersPerUser"] = "2"
            });

        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", null));
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(9, 0), "UTC", null));

        var result = await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(10, 0), "UTC", null));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public async Task AddReminder_ThrowsValidationException_ForZeroDiscordUserId()
    {
        using var host = CreateHost();

        var act = () => host.SendAsync(new AddDailyMissionReminderCommand(0, new TimeOnly(8, 0), "UTC", null));

        await act.Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task AddReminder_ReusesTheTimeZoneOfTheLastReminder_ButAsksOnTheFirst()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        var first = await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), null, null));
        first.Error.Type.Should().Be(ErrorType.Validation);

        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "Asia/Tokyo", null));
        await Task.Delay(20); // ids are ordered by the millisecond
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(7, 0), "Europe/Berlin", null));
        var added = await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(9, 0), null, null));

        added.Value.TimeZoneId.Should().Be("Europe/Berlin");
    }

    [Fact]
    public async Task EditReminder_SavesTheChange()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        var added = await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", "mine"));
        var result = await host.SendAsync(new EditDailyMissionReminderCommand(
            discordId, added.Value.ReminderId, new TimeOnly(21, 0), "Europe/Berlin", UseDefaultMessage: true));

        result.IsSuccess.Should().BeTrue();
        var reminder = (await host.SendAsync(new ListDailyMissionRemindersQuery(discordId))).Should().ContainSingle().Which;
        (reminder.LocalTime, reminder.TimeZoneId, reminder.CustomMessage)
            .Should().Be((new TimeOnly(21, 0), "Europe/Berlin", (string?)null));
    }

    [Fact]
    public async Task RemoveReminder_RemovesASingleReminder()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", null));
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(20, 0), "UTC", null));

        var reminders = await host.SendAsync(new ListDailyMissionRemindersQuery(discordId));
        var toRemove = reminders.First(r => r.LocalTime == new TimeOnly(8, 0));

        var result = await host.SendAsync(new RemoveDailyMissionReminderCommand(discordId, toRemove.Id));

        result.IsSuccess.Should().BeTrue();
        var remaining = await host.SendAsync(new ListDailyMissionRemindersQuery(discordId));
        remaining.Should().ContainSingle().Which.LocalTime.Should().Be(new TimeOnly(20, 0));
    }

    [Fact]
    public async Task RemoveReminder_ReturnsNotFound_WhenUnknownId()
    {
        using var host = CreateHost();

        var result = await host.SendAsync(new RemoveDailyMissionReminderCommand(NewDiscordId(), Guid.NewGuid()));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    [Fact]
    public async Task RemoveReminder_DoesNotRemoveAnotherUsersReminder()
    {
        var owner = NewDiscordId();
        var stranger = NewDiscordId();

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(owner, new TimeOnly(8, 0), "UTC", null));
        var ownerReminders = await host.SendAsync(new ListDailyMissionRemindersQuery(owner));
        var ownerReminderId = ownerReminders.Single().Id;

        // The stranger tries to remove the owner's reminder by id — scoped by owner, so it is not found.
        var result = await host.SendAsync(new RemoveDailyMissionReminderCommand(stranger, ownerReminderId));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.NotFound);
        (await host.SendAsync(new ListDailyMissionRemindersQuery(owner))).Should().ContainSingle();
    }

    [Fact]
    public async Task ClearReminders_RemovesAllRemindersForTheUser()
    {
        var discordId = NewDiscordId();

        using var host = CreateHost();
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(8, 0), "UTC", null));
        await host.SendAsync(new AddDailyMissionReminderCommand(discordId, new TimeOnly(20, 0), "UTC", null));

        var result = await host.SendAsync(new ClearDailyMissionRemindersCommand(discordId));

        result.IsSuccess.Should().BeTrue();
        (await host.SendAsync(new ListDailyMissionRemindersQuery(discordId))).Should().BeEmpty();
    }

    [Fact]
    public async Task ClearReminders_ReturnsNotFound_WhenNoneConfigured()
    {
        using var host = CreateHost();

        var result = await host.SendAsync(new ClearDailyMissionRemindersCommand(NewDiscordId()));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    [Fact]
    public async Task ListReminders_ReturnsEmpty_WhenNoneConfigured()
    {
        using var host = CreateHost();

        var reminders = await host.SendAsync(new ListDailyMissionRemindersQuery(NewDiscordId()));

        reminders.Should().BeEmpty();
    }

    [Fact]
    public async Task SendDueReminders_DeletesReminder_WhenUserHasLeftTheServer()
    {
        // Seed a reminder that is due right now (matched to the minute, as the handler truncates).
        var discordId = NewDiscordId();
        var now = DateTime.UtcNow;
        var dueNow = new TimeOnly(now.Hour, now.Minute);
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(DomainReminder.Create(discordId, dueNow, null, null));
            await seed.SaveChangesAsync();
        }

        using var host = CreateSendingHost();
        // Discord reports "no mutual guild" → the user has left the server.
        host.Mock<IDiscordDirectMessageAccess>()
            .SendDirectMessageAsync(discordId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.NotFound(DiscordDmErrorCodes.NoMutualGuild, "No mutual guild.")));

        await host.SendAsync(new SendDueRemindersCommand());

        (await host.SendAsync(new ListDailyMissionRemindersQuery(discordId))).Should().BeEmpty();
    }

    [Fact]
    public async Task CatchUpMissedReminders_SendsAMissedReminderOnce_AcrossRestarts()
    {
        // A reminder at 00:00 UTC has always already passed "now", so seeding it unsent
        // deterministically models a reminder whose time went by while the bot was down.
        var discordId = NewDiscordId();
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(DomainReminder.Create(discordId, TimeOnly.MinValue, null, null));
            await seed.SaveChangesAsync();
        }

        using var host = new MediatorTestHost(
            fixture.ConnectionString,
            configurationValues: new Dictionary<string, string?>
            {
                ["DailyMissionReminder:Schedule"] = "0 * * ? * * *",
                ["DailyMissionReminder:DefaultMessage"] = "Don't forget to complete {{outstanding_text}}"
            });
        host.Mock<IDiscordDirectMessageAccess>()
            .SendDirectMessageAsync(discordId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        await host.SendAsync(new CatchUpMissedRemindersCommand());
        // A second catch-up — the bot restarting again the same day — must not send a duplicate.
        await host.SendAsync(new CatchUpMissedRemindersCommand());

        await host.Mock<IDiscordDirectMessageAccess>()
            .Received(1)
            .SendDirectMessageAsync(discordId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendDueReminders_SendsNothing_WhenNoReminderIsDue()
    {
        // Seed a reminder scheduled two hours from now so it is never "due" during the run.
        var discordId = NewDiscordId();
        var notDue = TimeOnly.FromDateTime(DateTime.UtcNow).AddHours(2);
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(DomainReminder.Create(discordId, notDue, null, null));
            await seed.SaveChangesAsync();
        }

        using var host = CreateSendingHost();
        await host.SendAsync(new SendDueRemindersCommand());

        await host.Mock<IDiscordDirectMessageAccess>()
            .DidNotReceive()
            .SendDirectMessageAsync(discordId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
