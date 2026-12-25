using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.DailyMissionReminder;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;
using Xunit;
using DailyMissionReminderEntity = Entities.DailyMissionReminder;

namespace GeoClubBot.Tests.Application.UseCases.DailyMissionReminderTests;

public sealed class DailyMissionReminderHandlersTests
{
    private const ulong DiscordUserId = 123UL;
    private const string DefaultMessage = "Don't forget to {{outstanding_text}}";
    private static readonly Guid ClubId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
    private const int MaxReminders = 5;

    private readonly IDailyMissionReminderRepository _reminders = Substitute.For<IDailyMissionReminderRepository>();
    private readonly IDiscordDirectMessageAccess _dm = Substitute.For<IDiscordDirectMessageAccess>();
    private readonly IClubMemberRepository _members = Substitute.For<IClubMemberRepository>();
    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly ILogger<DailyMissionReminderHandlers> _logger = Substitute.For<ILogger<DailyMissionReminderHandlers>>();

    public DailyMissionReminderHandlersTests()
    {
        // Default: the user has no reminders yet.
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(new List<DailyMissionReminderEntity>());
        _mediator.Send(Arg.Any<GetLinkedGeoGuessrUserQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GeoGuessrUser>.Failure(Error.NotFound("not_linked", "Not linked.")));
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
    }

    private void ArrangeReminders(params DailyMissionReminderEntity[] existing) =>
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>()).Returns([.. existing]);

    private DailyMissionReminderHandlers CreateHandler() => new(
        _reminders,
        _dm,
        _members,
        _mediator,
        Options.Create(new DailyMissionReminderConfiguration
        {
            Schedule = "0 * * * * ?",
            DefaultMessage = DefaultMessage,
            MaxRemindersPerUser = MaxReminders
        }),
        Options.Create(new MissionBoardConfiguration()),
        new GeoGuessrConfigurationBuilder()
            .WithClubEntry(new GeoGuessrClubEntry { ClubId = ClubId, NcfaToken = "x", IsMain = true })
            .BuildOptions(),
        new FakeTimeProvider(Now),
        _logger);

    // ---- Add ----

    [Fact]
    public async Task Add_CreatesReminder_AndSendsConfirmationDm_ReturningAddedWhenDelivered()
    {
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(8, 30), "UTC", null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Outcome.Should().Be(AddReminderOutcome.Added);
        result.Value.DmDelivery.IsSuccess.Should().BeTrue();
        _reminders.Received(1).AddReminder(Arg.Any<DailyMissionReminderEntity>());
        await _dm.Received(1).SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_UpdatesExistingReminder_WhenOneExistsAtTheSameTime()
    {
        var existing = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 30), null, "old");
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(new List<DailyMissionReminderEntity> { existing });
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(8, 30), "UTC", "new"),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Outcome.Should().Be(AddReminderOutcome.Updated);
        result.Value.ReminderId.Should().Be(existing.Id);
        existing.CustomMessage.Should().Be("new");
        _reminders.DidNotReceive().AddReminder(Arg.Any<DailyMissionReminderEntity>());
    }

    [Fact]
    public async Task Add_StoresTheLocalTimeAndTimeZone_NotAUtcTime()
    {
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), "Europe/Berlin", null),
            CancellationToken.None);

        _reminders.Received(1).AddReminder(Arg.Is<DailyMissionReminderEntity>(r =>
            r!.LocalTime == new TimeOnly(9, 0) && r.TimeZoneId == "Europe/Berlin"));
    }

    [Fact]
    public async Task Add_UpdatesExistingReminder_AtTheSameMomentInAnotherTimeZone()
    {
        // Added as UTC before the member gave a time zone; 07:00 UTC is 09:00 in Berlin in summer.
        var existing = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(7, 0), null, null);
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(new List<DailyMissionReminderEntity> { existing });
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), "Europe/Berlin", null),
            CancellationToken.None);

        result.Value.Outcome.Should().Be(AddReminderOutcome.Updated);
        existing.LocalTime.Should().Be(new TimeOnly(9, 0));
        existing.TimeZoneId.Should().Be("Europe/Berlin");
    }

    [Fact]
    public async Task Add_ReturnsConflict_WhenAtLimit_AndDoesNotSendDm()
    {
        var existing = Enumerable.Range(0, MaxReminders)
            .Select(i => DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, i), null, null))
            .ToList();
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(existing);

        var result = await CreateHandler().Handle(
            // A brand-new time (09:00) so it isn't treated as an update of an existing one.
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), "UTC", null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.Conflict);
        _reminders.DidNotReceive().AddReminder(Arg.Any<DailyMissionReminderEntity>());
        await _dm.DidNotReceive().SendDirectMessageAsync(
            Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_AtLimit_StillUpdatesReminderAtSameTime()
    {
        var existing = Enumerable.Range(0, MaxReminders)
            .Select(i => DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, i), null, null))
            .ToList();
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(existing);
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        // 08:00 collides with an existing reminder → update, not a new insert, so the limit doesn't apply.
        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(8, 0), "UTC", "updated"),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Outcome.Should().Be(AddReminderOutcome.Updated);
    }

    [Fact]
    public async Task Add_ReturnsForbiddenDmDelivery_WhenUserHasDmsDisabled_ButStillPersists()
    {
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.Forbidden("discord.dm.disabled", "DMs disabled.")));

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(8, 30), "UTC", null),
            CancellationToken.None);

        // The add itself succeeds; only the confirmation DM delivery reports the Forbidden error.
        result.IsSuccess.Should().BeTrue();
        result.Value.DmDelivery.IsFailure.Should().BeTrue();
        result.Value.DmDelivery.Error.Type.Should().Be(ErrorType.Forbidden);
        _reminders.Received(1).AddReminder(Arg.Any<DailyMissionReminderEntity>());
    }

    [Fact]
    public async Task Add_ConfirmationDm_ContainsScheduleAndCustomMessage()
    {
        _dm.SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 5), "Europe/Berlin", "wake up!"),
            CancellationToken.None);

        await _dm.Received(1).SendDirectMessageAsync(
            DiscordUserId,
            Arg.Is<string>(m => m!.Contains("09:05") && m.Contains("Europe/Berlin") && m.Contains("wake up!")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_AsksForTheTimeZone_WhenNoneIsKnown()
    {
        // One stored before a time zone was asked for: nobody chose UTC for it.
        ArrangeReminders(DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(7, 0), null, null));

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), null, null), CancellationToken.None);

        result.Error.Code.Should().Be(DailyMissionReminderHandlers.TimeZoneNeededCode);
        _reminders.DidNotReceive().AddReminder(Arg.Any<DailyMissionReminderEntity>());
        await _dm.DidNotReceive().SendDirectMessageAsync(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_UsesTheTimeZoneOfTheReminderAddedLast()
    {
        var older = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(20, 0), "Asia/Tokyo", null);
        await Task.Delay(20); // ids are ordered by the millisecond
        var newer = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(7, 0), "Europe/Berlin", null);
        ArrangeReminders(newer, older);

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), " ", null), CancellationToken.None);

        result.Value.TimeZoneId.Should().Be("Europe/Berlin");
        _reminders.Received(1).AddReminder(Arg.Is<DailyMissionReminderEntity>(r => r!.TimeZoneId == "Europe/Berlin"));
    }

    [Fact]
    public async Task Add_AtTheSameTime_KeepsTodaysReminderMarkedAsSent()
    {
        var existing = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 0), "UTC", null);
        existing.MarkSent(new DateOnly(2026, 7, 1));
        ArrangeReminders(existing);

        await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(8, 0), "UTC", "new"), CancellationToken.None);

        ReminderSchedule.FindMissed(existing, Now).Should().BeNull();
    }

    [Fact]
    public async Task Add_ShowsTheReminderAsItWillRead_InsteadOfThePlaceholder()
    {
        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), "UTC", null), CancellationToken.None);

        // Not linked, so the example promises no details of the board.
        result.Value.Example.Should().Be(
            "Don't forget to play the daily challenge (or a duel) and claim a club mission if one is free!");
        await _dm.Received(1).SendDirectMessageAsync(
            DiscordUserId,
            Arg.Is<string>(m => m!.EndsWith(result.Value.Example!) && !m.Contains("{{")),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_ShowsMissionsInTheExample_OnlyToMembersOfAClub(bool inClub)
    {
        var user = GeoGuessrUser.Create("user-1", "Player1", DiscordUserId);
        _mediator.Send(Arg.Any<GetLinkedGeoGuessrUserQuery>(), Arg.Any<CancellationToken>()).Returns(user);
        if (inClub)
        {
            _members.ReadClubMemberByUserIdAsync("user-1", Arg.Any<CancellationToken>())
                .Returns(new ClubMemberBuilder().WithUserId("user-1").InClub(ClubId).Build());
        }

        var result = await CreateHandler().Handle(
            new AddDailyMissionReminderCommand(DiscordUserId, new TimeOnly(9, 0), "UTC", null), CancellationToken.None);

        if (inClub)
        {
            result.Value.Example.Should().Contain("5 still free on board 3").And.Contain("<t:").And.NotContain("{{");
        }
        else
        {
            result.Value.Example.Should().Be("Don't forget to play the daily challenge (or a duel)!");
        }
    }

    // ---- Edit ----

    [Fact]
    public async Task Edit_ChangesOnlyWhatIsGiven()
    {
        var reminder = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 0), "Europe/Berlin", "mine");
        ArrangeReminders(reminder);
        var handler = CreateHandler();

        await handler.Handle(new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, LocalTime: new TimeOnly(21, 0)), CancellationToken.None);
        (reminder.LocalTime, reminder.TimeZoneId, reminder.CustomMessage).Should().Be((new TimeOnly(21, 0), "Europe/Berlin", "mine"));

        await handler.Handle(new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, TimeZoneId: "Asia/Tokyo"), CancellationToken.None);
        (reminder.LocalTime, reminder.TimeZoneId, reminder.CustomMessage).Should().Be((new TimeOnly(21, 0), "Asia/Tokyo", "mine"));

        await handler.Handle(new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, CustomMessage: "yours"), CancellationToken.None);
        (reminder.LocalTime, reminder.TimeZoneId, reminder.CustomMessage).Should().Be((new TimeOnly(21, 0), "Asia/Tokyo", "yours"));

        var result = await handler.Handle(new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, UseDefaultMessage: true), CancellationToken.None);
        (reminder.LocalTime, reminder.TimeZoneId, reminder.CustomMessage).Should().Be((new TimeOnly(21, 0), "Asia/Tokyo", (string?)null));
        result.Value.Example.Should().StartWith("Don't forget to play");
    }

    [Theory]
    [InlineData(20, "UTC")]
    [InlineData(22, "Europe/Berlin")] // the same moment in July
    public async Task Edit_RefusesATimeAnotherReminderHas(int hour, string zone)
    {
        var reminder = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 0), "UTC", null);
        ArrangeReminders(reminder, DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(20, 0), "UTC", null));

        var result = await CreateHandler().Handle(
            new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, new TimeOnly(hour, 0), zone), CancellationToken.None);

        result.Error.Type.Should().Be(ErrorType.Conflict);
        reminder.LocalTime.Should().Be(new TimeOnly(8, 0));
    }

    [Fact]
    public async Task Edit_DoesNotSendTodaysReminderAgain_WhenItWasSentAlready()
    {
        var reminder = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 0), "UTC", null);
        reminder.MarkSent(new DateOnly(2026, 7, 1));
        ArrangeReminders(reminder);

        var result = await CreateHandler().Handle(
            new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, new TimeOnly(20, 0)), CancellationToken.None);

        result.Value.NextAt.Should().Be(new DateTimeOffset(2026, 7, 2, 20, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Edit_FiresToday_WhenTodaysReminderWasNotSentYet()
    {
        var reminder = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(18, 0), "UTC", null);
        reminder.MarkSent(new DateOnly(2026, 6, 30));
        ArrangeReminders(reminder);

        var result = await CreateHandler().Handle(
            new EditDailyMissionReminderCommand(DiscordUserId, reminder.Id, new TimeOnly(20, 0)), CancellationToken.None);

        result.Value.NextAt.Should().Be(new DateTimeOffset(2026, 7, 1, 20, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Edit_ReturnsNotFound_ForAReminderTheMemberDoesNotHave()
    {
        var result = await CreateHandler().Handle(
            new EditDailyMissionReminderCommand(DiscordUserId, Guid.NewGuid(), new TimeOnly(20, 0)), CancellationToken.None);

        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    // ---- Remove ----

    [Fact]
    public async Task Remove_DeletesReminder_WhenItExists()
    {
        var reminder = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 30), null, null);
        _reminders.ReadReminderForUpdateAsync(reminder.Id, DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(reminder);

        var result = await CreateHandler().Handle(
            new RemoveDailyMissionReminderCommand(DiscordUserId, reminder.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _reminders.Received(1).DeleteReminder(reminder);
    }

    [Fact]
    public async Task Remove_ReturnsNotFound_WhenReminderDoesNotExist()
    {
        _reminders.ReadReminderForUpdateAsync(Arg.Any<Guid>(), DiscordUserId, Arg.Any<CancellationToken>())
            .Returns((DailyMissionReminderEntity?)null);

        var result = await CreateHandler().Handle(
            new RemoveDailyMissionReminderCommand(DiscordUserId, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.NotFound);
        _reminders.DidNotReceive().DeleteReminder(Arg.Any<DailyMissionReminderEntity>());
    }

    // ---- Clear ----

    [Fact]
    public async Task Clear_DeletesAllReminders_WhenAnyExist()
    {
        var first = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 0), null, null);
        var second = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(20, 0), null, null);
        _reminders.ReadRemindersForUpdateAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(new List<DailyMissionReminderEntity> { first, second });

        var result = await CreateHandler().Handle(
            new ClearDailyMissionRemindersCommand(DiscordUserId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _reminders.Received(1).DeleteReminder(first);
        _reminders.Received(1).DeleteReminder(second);
    }

    [Fact]
    public async Task Clear_ReturnsNotFound_WhenNoneConfigured()
    {
        var result = await CreateHandler().Handle(
            new ClearDailyMissionRemindersCommand(DiscordUserId), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    // ---- List ----

    [Fact]
    public async Task List_ReturnsReminders()
    {
        var reminder = DailyMissionReminderEntity.Create(DiscordUserId, new TimeOnly(8, 0), null, null);
        _reminders.ReadRemindersAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns(new List<DailyMissionReminderEntity> { reminder });

        var result = await CreateHandler().Handle(
            new ListDailyMissionRemindersQuery(DiscordUserId), CancellationToken.None);

        result.Should().ContainSingle().Which.Should().BeSameAs(reminder);
    }
}
