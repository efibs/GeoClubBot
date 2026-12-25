using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.OutputPorts.Notifications;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.ClubMemberActivity;
using UseCases.UseCases.ClubMemberActivity.ActivityCheckPhases;
using UseCases.UseCases.ClubMembers;
using UseCases.UseCases.Strikes;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ClubMemberActivity;

/// <summary>
/// Covers how <see cref="CheckGeoGuessrPlayerActivityHandler"/> sequences its phases. The phases
/// themselves are the real (sealed) types wired to substituted collaborators, so the ordering the
/// handler relies on is exercised for real.
/// </summary>
public sealed class CheckGeoGuessrPlayerActivityHandlerTests
{
    private static readonly Guid ClubId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private const string UserId = "user-1";
    private const string Nickname = "Player1";
    private const ulong DiscordUserId = 42;

    private readonly IGeoGuessrClientFactory _clientFactory = Substitute.For<IGeoGuessrClientFactory>();
    private readonly IGeoGuessrClient _client = Substitute.For<IGeoGuessrClient>();
    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly IStrikesRepository _strikes = Substitute.For<IStrikesRepository>();
    private readonly IClubMemberRepository _clubMembers = Substitute.For<IClubMemberRepository>();
    private readonly IExcusesRepository _excuses = Substitute.For<IExcusesRepository>();
    private readonly IHistoryRepository _history = Substitute.For<IHistoryRepository>();
    private readonly IClubRepository _clubs = Substitute.For<IClubRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IActivityStatusMessageSender _messageSender = Substitute.For<IActivityStatusMessageSender>();
    private readonly IActivityReportPublishGate _publishGate = Substitute.For<IActivityReportPublishGate>();
    private readonly IGeoGuessrActivityReader _activityReader = Substitute.For<IGeoGuessrActivityReader>();
    private readonly IDiscordDirectMessageAccess _directMessages = Substitute.For<IDiscordDirectMessageAccess>();
    private readonly IMissionClaimRepository _missionClaims = Substitute.For<IMissionClaimRepository>();

    private readonly GeoGuessrClubEntry _clubEntry = new() { ClubId = ClubId, NcfaToken = "x", IsMain = true };
    private readonly ActivityCheckerConfiguration _activityConfig = new()
    {
        Schedule = "0 0 0 * * ?",
        TextChannelId = 1,
        MinXP = 0,
        Requirements = new Dictionary<string, int> { ["DailyChallengeOrDuel"] = 6, ["BoardMission"] = 2 },
        RuleXp = new RuleXpConfiguration
        {
            ExcludedKinds = ["BoardClearBonus"],
            MaxCountedPerWeek = new Dictionary<string, int> { ["BoardMission"] = 3 }
        },
        MaxFeedLookback = TimeSpan.FromDays(8),
        GracePeriodDays = 0,
        MaxNumStrikes = 3,
        HistoryKeepTimeSpan = TimeSpan.FromDays(60),
        StrikeDecayTimeSpan = TimeSpan.FromDays(60),
        AverageXpTopN = 1,
        AverageXpHistoryDepth = 2,
    };

    public CheckGeoGuessrPlayerActivityHandlerTests()
    {
        var joinedAt = DateTimeOffset.UtcNow.AddMonths(-6);
        var user = GeoGuessrUser.Create(UserId, Nickname, DiscordUserId);

        _clientFactory.CreateClient(Arg.Any<Guid>()).Returns(_client);
        _client.ReadClubMembersAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns([BuildApiMember(UserId, Nickname, xp: 320, joinedAt)]);

        _clubs.ReadForUpdateByIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns(Entities.Club.Create(ClubId, "club", level: 1, latestActivityCheckTime: DateTimeOffset.UtcNow.AddDays(-10)));
        _history.ReadLatestHistoryEntryProjectionsByClubIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns([]);
        _excuses.ReadExcuseProjectionsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _clubMembers.ReadClubMembersByUserIdsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, ClubMember>
            {
                [UserId] = ClubMember.Create(user, ClubId, xp: 320, joinedAt)
            });
        _strikes.ReadActiveStrikeCountsByMemberUserIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int>());
        _publishGate.AcquireAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IAsyncDisposable>());
        _mediator.Send(Arg.Any<CalculateAverageXpQuery>(), Arg.Any<CancellationToken>())
            .Returns([new ClubMemberAverageXp(Nickname, AverageXp: 130, joinedAt)]);
        _activityReader.ReadActivitiesSinceAsync(ClubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([]);
    }

    [Fact]
    public async Task Handle_ReadsTheFeed_NoFurtherBackThanTheLookback()
    {
        // The last check was 10 days ago (e.g. downtime); the check reads at most 8 days of feed.
        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        await _activityReader.Received(1).ReadActivitiesSinceAsync(
            ClubId,
            Arg.Is<DateTimeOffset>(since => since > DateTimeOffset.UtcNow.AddDays(-8).AddMinutes(-1)
                                            && since < DateTimeOffset.UtcNow.AddDays(-8).AddMinutes(1)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_JudgesTheRequirements_OnTheWindowsFeedEntriesOnly()
    {
        var now = DateTimeOffset.UtcNow;
        _clubs.ReadForUpdateByIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns(Entities.Club.Create(ClubId, "club", level: 1, latestActivityCheckTime: now.AddDays(-7)));
        _activityReader.ReadActivitiesSinceAsync(ClubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, 6).Select(i => ClubActivities.Challenge(UserId, now.AddDays(-6 + i)))
                .Append(ClubActivities.BoardMission(UserId, now.AddDays(-3)))
                // Before the window: last week's mission must not count for this week.
                .Append(ClubActivities.BoardMission(UserId, now.AddDays(-7).AddHours(-1)))
                .ToList());

        var statuses = await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        statuses.Should().ContainSingle();
        statuses[0].TargetAchieved.Should().BeFalse();
        statuses[0].FailedRequirementsText.Should().Be("club missions 1/2");
        await _messageSender.Received(1).SendActivityStatusUpdateMessageAsync(
            Arg.Any<List<ClubMemberActivityStatus>>(), "club", "streak 6 · club missions 2", 3, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CountsAnEntryMadeAtTheVeryStartOfTheWindow()
    {
        var now = DateTimeOffset.UtcNow;
        var lastCheck = now.AddDays(-7);
        _clubs.ReadForUpdateByIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns(Entities.Club.Create(ClubId, "club", level: 1, latestActivityCheckTime: lastCheck));
        _activityReader.ReadActivitiesSinceAsync(ClubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, 6).Select(i => ClubActivities.Challenge(UserId, now.AddDays(-6 + i)))
                .Append(ClubActivities.BoardMission(UserId, lastCheck))
                .Append(ClubActivities.BoardMission(UserId, now.AddDays(-3)))
                .ToList());

        var statuses = await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        statuses.Should().ContainSingle().Which.TargetAchieved.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_RecordsTheCheckOnTheClub_SoTheNextWindowStartsHere()
    {
        var club = Entities.Club.Create(ClubId, "club", level: 1, latestActivityCheckTime: DateTimeOffset.UtcNow.AddDays(-7));
        _clubs.ReadForUpdateByIdAsync(ClubId, Arg.Any<CancellationToken>()).Returns(club);

        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        club.LatestActivityCheckTime.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Handle_RecordsTheWeeksRuleXpOnTheNewSnapshot()
    {
        var now = DateTimeOffset.UtcNow;
        _activityReader.ReadActivitiesSinceAsync(ClubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([ClubActivities.Challenge(UserId, now.AddDays(-1)), ClubActivities.BoardBonus(UserId, now.AddDays(-1))]);

        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        _history.Received(1).CreateHistoryEntries(
            Arg.Is<ICollection<ClubMemberHistoryEntry>>(entries => entries!.Single().RuleXp == 20));
    }

    [Fact]
    public async Task Handle_CommitsTheNewHistorySnapshot_BeforeTheAverageXpRollupReadsIt()
    {
        // Regression for #236: the rollup dispatches CalculateAverageXpQuery, which re-reads the
        // history table from the database. If the snapshot recorded by THIS check is still sitting
        // in the change tracker, the query only sees the older rows and averages the N intervals
        // BEFORE the one that just closed (reporting e.g. 100 instead of 130).
        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        Received.InOrder(() =>
        {
            _history.CreateHistoryEntries(Arg.Any<ICollection<ClubMemberHistoryEntry>>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _mediator.Send(Arg.Any<CalculateAverageXpQuery>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Handle_RecordsASnapshotOfTheCurrentRosterXp_AndForwardsTheRollupResult()
    {
        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        // The snapshot closing the interval carries the roster XP, so the newest difference the
        // rollup averages is "XP gained since the previous check".
        _history.Received(1).CreateHistoryEntries(
            Arg.Is<ICollection<ClubMemberHistoryEntry>>(entries =>
                entries!.Count == 1 && entries.Single().UserId == UserId && entries.Single().Xp == 320));

        await _mediator.Received(1).Send(
            Arg.Is<CalculateAverageXpQuery>(q => q!.ClubId == ClubId && q.HistoryDepth == 2),
            Arg.Any<CancellationToken>());
        await _messageSender.Received(1).SendAverageXpMessageAsync(
            Arg.Is<List<ClubMemberAverageXp>>(top => top!.Count == 1 && top[0].AverageXp == 130),
            Arg.Any<List<ClubMemberAverageXp>>(),
            Arg.Any<string>(),
            2,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StillCommits_WhenTheAverageXpRollupIsDisabled()
    {
        _activityConfig.AverageXpTopN = null;
        _activityConfig.AverageXpBottomN = null;

        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        await _mediator.DidNotReceive().Send(Arg.Any<CalculateAverageXpQuery>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ReportsTheSlowestAndUnfinishedMissionClaimers_OverTheAverageWindow()
    {
        var now = DateTimeOffset.UtcNow;
        _activityConfig.MissionCompletionSlowestN = 3;
        _missionClaims.ReadClaimsOfClubAsync(ClubId, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                MissionClaims.Completed(UserId, now.AddDays(-2), TimeSpan.FromHours(30), ClubId),
                // Before the check window (8 days) but within the 14-day average window: counted.
                MissionClaims.Completed(UserId, now.AddDays(-12), TimeSpan.FromHours(10), ClubId),
                // Before the average window: left out.
                MissionClaims.Completed(UserId, now.AddDays(-16), TimeSpan.FromHours(100), ClubId),
                MissionClaims.Unfinished(UserId, now.AddHours(-5), periodEnd: now.AddDays(1), ClubId),
                // Not a member (any more): left out.
                MissionClaims.Completed("someone-who-left", now.AddDays(-2), TimeSpan.FromHours(90), ClubId)
            ]);

        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        await _messageSender.Received(1).SendMissionCompletionMessageAsync(
            Arg.Is<List<ClubMemberMissionCompletion>>(slowest =>
                slowest!.Count == 1 && slowest[0].Nickname == Nickname
                                    && slowest[0].Times.CompletedCount == 2
                                    && slowest[0].Times.AverageCompletionTime == TimeSpan.FromHours(20)),
            Arg.Is<List<ClubMemberMissionCompletion>>(unfinished =>
                unfinished!.Count == 1 && unfinished[0].Times.OpenClaimAge != null),
            TimeSpan.FromDays(14),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SkipsTheMissionCompletionReport_ByDefault()
    {
        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        await _missionClaims.DidNotReceiveWithAnyArgs().ReadClaimsOfClubAsync(default, default, default);
        await _messageSender.DidNotReceiveWithAnyArgs().SendMissionCompletionMessageAsync(default!, default!, default);
    }

    [Fact]
    public async Task Handle_TellsTheStruckMember_OnlyOnceTheStrikeIsSaved()
    {
        await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _directMessages.SendDirectMessageAsync(
                DiscordUserId, Arg.Is<string>(m => m!.Contains("1 of 3 strikes")), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Handle_TellsNobody_WhenTheStrikesCouldNotBeSaved()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("db"));

        var act = () => CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        await _directMessages.DidNotReceiveWithAnyArgs().SendDirectMessageAsync(default, default!);
    }

    [Fact]
    public async Task Handle_TellsTheStruckMember_EvenWhenTheReportFails()
    {
        _messageSender.SendActivityStatusUpdateMessageAsync(default!, default!, default!, default)
            .ReturnsForAnyArgs(_ => throw new InvalidOperationException("Discord"));

        var act = () => CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        await _directMessages.ReceivedWithAnyArgs(1).SendDirectMessageAsync(default, default!);
    }

    [Fact]
    public async Task Handle_Succeeds_WhenTheMemberCannotBeTold()
    {
        _directMessages.SendDirectMessageAsync(default, default!)
            .ReturnsForAnyArgs<Result>(_ => throw new HttpRequestException("Discord"));

        var statuses = await CreateHandler().Handle(new CheckGeoGuessrPlayerActivityCommand(ClubId), CancellationToken.None);

        statuses.Should().ContainSingle();
    }

    private CheckGeoGuessrPlayerActivityHandler CreateHandler()
    {
        var geoGuessrConfig = new GeoGuessrConfiguration
        {
            SyncSchedule = "0 0 0 * * ?",
            ActivityNcfaToken = "x",
            UserProfileNcfaToken = "x",
            Clubs = [_clubEntry],
        };

        return new CheckGeoGuessrPlayerActivityHandler(
            new ActivityCheckSyncStep(_clientFactory, _mediator, new ClubMemberSyncGate()),
            new ActivityStatusCalculator(_strikes, _clubMembers, NullLogger<ActivityStatusCalculator>.Instance),
            new ActivityAverageXpRollupStep(_mediator, _messageSender),
            new MissionCompletionReportStep(
                _missionClaims, _messageSender,
                Options.Create(new MissionClaimTrackingConfiguration { Schedule = "0 0 * ? * * *" })),
            new NewStrikeNotifier(
                Substitute.For<IDiscordMessageAccess>(), _directMessages, _clubMembers, _mediator, Options.Create(_activityConfig), TimeProvider.System,
                NullLogger<NewStrikeNotifier>.Instance),
            _excuses,
            _history,
            _clubs,
            _unitOfWork,
            _messageSender,
            _publishGate,
            _activityReader,
            ClubActivities.Classifier(),
            Options.Create(geoGuessrConfig),
            Options.Create(_activityConfig),
            NullLogger<CheckGeoGuessrPlayerActivityHandler>.Instance);
    }

    private static ClubMemberDto BuildApiMember(string userId, string nickname, int xp, DateTimeOffset joinedAt) =>
        new()
        {
            User = new ClubMemberUserDto
            {
                UserId = userId,
                Nick = nickname,
                Avatar = "",
                FullBodyAvatar = "",
                BorderUrl = "",
                IsVerified = false,
                Flair = 0,
                CountryCode = "us",
                TierId = 0,
                ClubUserType = 0,
            },
            Role = 0,
            JoinedAt = joinedAt,
            Xp = xp,
            WeeklyXp = 0,
        };
}
