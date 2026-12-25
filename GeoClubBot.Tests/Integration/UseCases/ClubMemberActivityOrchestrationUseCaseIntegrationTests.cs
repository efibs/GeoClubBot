using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.OutputPorts.Notifications;
using UseCases.OutputPorts.Rendering;
using UseCases.UseCases.ClubMemberActivity;
using Xunit;

namespace GeoClubBot.Tests.Integration.UseCases;

/// <summary>
/// Exercises the GeoGuessr-orchestration activity use cases end-to-end through the real MediatR
/// pipeline: <see cref="CheckGeoGuessrPlayerActivityCommand"/> (the multi-phase strike checker),
/// <see cref="ClubMemberActivityRewardCommand"/> (MVP announcement + role assignment) and
/// <see cref="RenderPlayerActivityQuery"/> (history chart). The GeoGuessr roster, Discord access and
/// chart renderer are substituted; strikes / history are asserted against Postgres.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ClubMemberActivityOrchestrationUseCaseIntegrationTests(PostgresFixture fixture)
{
    private static string NewUserId() => Guid.NewGuid().ToString("N")[..24];
    private static string NewNickname() => $"nick-{Guid.NewGuid():N}"[..30];
    private static ulong NewDiscordId() => (ulong)Random.Shared.NextInt64(1_000_000_000_000_000L, long.MaxValue);

    /// <summary>
    /// Host whose main club is <paramref name="mainClubId"/> and whose weekly requirements are the
    /// club's: 6 streak days and 2 board missions. Passing <paramref name="averageXpTopN"/> also
    /// switches on the average-XP rollup phase.
    /// </summary>
    private MediatorTestHost CreateActivityHost(
        Guid mainClubId,
        int? averageXpTopN = null,
        int averageXpHistoryDepth = 4) =>
        new(fixture.ConnectionString, services =>
        {
            services.AddSingleton(Options.Create(new GeoGuessrConfiguration
            {
                SyncSchedule = "0 0 0 * * ?",
                ActivityNcfaToken = "x",
                UserProfileNcfaToken = "x",
                Clubs = [new GeoGuessrClubEntry { ClubId = mainClubId, NcfaToken = "x", IsMain = true }],
            }));
            services.AddSingleton(Options.Create(new ActivityCheckerConfiguration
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
                GracePeriodDays = 0,
                MaxNumStrikes = 3,
                HistoryKeepTimeSpan = TimeSpan.FromDays(60),
                StrikeDecayTimeSpan = TimeSpan.FromDays(60),
                AverageXpTopN = averageXpTopN,
                AverageXpHistoryDepth = averageXpHistoryDepth,
            }));
        });

    private static ClubMemberDto BuildMemberDto(string userId, string nickname, int xp, DateTimeOffset? joinedAt = null) => new()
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
            CountryCode = "",
            TierId = 0,
            ClubUserType = 0,
        },
        Role = 0,
        JoinedAt = joinedAt ?? DateTimeOffset.UtcNow.AddMonths(-2),
        Xp = xp,
        WeeklyXp = 0,
    };

    private void ArrangeRoster(MediatorTestHost host, Guid clubId, params ClubMemberDto[] members)
    {
        var client = Substitute.For<IGeoGuessrClient>();
        client.ReadClubMembersAsync(clubId, Arg.Any<CancellationToken>())
            .Returns([.. members]);
        host.Mock<IGeoGuessrClientFactory>().CreateClient(clubId).Returns(client);
    }

    private static void ArrangeFeed(MediatorTestHost host, Guid clubId, params ReadClubActivitiesItemDto[] activities) =>
        host.Mock<IGeoGuessrActivityReader>()
            .ReadActivitiesSinceAsync(clubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(activities);

    /// <summary>A week of the streak kept on <paramref name="streakDays"/> days plus <paramref name="missions"/> board missions.</summary>
    private static IEnumerable<ReadClubActivitiesItemDto> Week(string userId, int streakDays, int missions)
    {
        var now = DateTimeOffset.UtcNow;
        return Enumerable.Range(0, streakDays).Select(i => ClubActivities.Challenge(userId, now.AddDays(-6).AddHours(i * 20)))
            .Concat(Enumerable.Range(0, missions).Select(i => ClubActivities.BoardMission(userId, now.AddDays(-5).AddHours(i))));
    }

    [Fact]
    public async Task CheckGeoGuessrPlayerActivity_StrikesTheMemberWhoMissedARequirement_AndSparesTheActiveOne()
    {
        var clubId = Guid.NewGuid();
        var active = (userId: NewUserId(), nickname: NewNickname());
        var inactive = (userId: NewUserId(), nickname: NewNickname());
        var lastCheck = DateTimeOffset.UtcNow.AddDays(-7);

        await using (var seed = fixture.CreateDbContext())
        {
            // The interval start comes from the club's recorded check time, not from history.
            seed.Add(Entities.Club.Create(clubId, $"club-{clubId:N}", level: 1, latestActivityCheckTime: lastCheck));
            foreach (var (userId, nickname) in new[] { active, inactive })
            {
                var user = GeoGuessrUser.Create(userId, nickname);
                seed.Add(user);
                seed.Add(ClubMember.Create(user, clubId, xp: 500, joinedAt: DateTimeOffset.UtcNow.AddMonths(-2)));
                seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 500, lastCheck));
            }
            await seed.SaveChangesAsync();
        }

        using var host = CreateActivityHost(clubId);
        ArrangeRoster(host, clubId,
            BuildMemberDto(active.userId, active.nickname, xp: 700),
            BuildMemberDto(inactive.userId, inactive.nickname, xp: 780));
        // Active kept the streak and did two missions; inactive has more raw XP (board bonuses)
        // but only one mission of their own → strike.
        ArrangeFeed(host, clubId, [
            .. Week(active.userId, streakDays: 6, missions: 2),
            .. Week(inactive.userId, streakDays: 7, missions: 1),
            ClubActivities.BoardBonus(inactive.userId, DateTimeOffset.UtcNow.AddDays(-2)),
        ]);

        var statuses = await host.SendAsync(new CheckGeoGuessrPlayerActivityCommand(clubId));

        statuses.Should().HaveCount(2);
        statuses.Single(s => s.UserId == active.userId).TargetAchieved.Should().BeTrue();
        var inactiveStatus = statuses.Single(s => s.UserId == inactive.userId);
        inactiveStatus.TargetAchieved.Should().BeFalse();
        inactiveStatus.NumStrikes.Should().Be(1);
        inactiveStatus.FailedRequirementsText.Should().Be("club missions 1/2");

        await using var read = fixture.CreateDbContext();
        var inactiveStrikes = await read.ClubMemberStrikes.AsNoTracking()
            .CountAsync(s => s.UserId == inactive.userId && !s.Revoked);
        inactiveStrikes.Should().Be(1);
        var activeStrikes = await read.ClubMemberStrikes.AsNoTracking()
            .CountAsync(s => s.UserId == active.userId);
        activeStrikes.Should().Be(0);

        // A fresh history snapshot is recorded for every member on each check.
        var inactiveHistoryCount = await read.ClubMemberHistoryEntries.AsNoTracking()
            .CountAsync(h => h.UserId == inactive.userId);
        inactiveHistoryCount.Should().Be(2);

        // ...and carries what the member did in the week, so later averages use rule XP.
        var newest = await read.ClubMemberHistoryEntries.AsNoTracking()
            .Where(h => h.UserId == inactive.userId)
            .OrderByDescending(h => h.Timestamp)
            .FirstAsync();
        newest.StreakDays.Should().Be(7);
        newest.BoardMissionCount.Should().Be(1);
        newest.RuleXp.Should().Be(160, "7 streak days and 1 mission; the board bonus is not rule XP");

        // The check must advance the club's recorded check time to ~now.
        var club = await read.Clubs.AsNoTracking().SingleAsync(c => c.ClubId == clubId);
        club.LatestActivityCheckTime.Should().NotBeNull();
        club.LatestActivityCheckTime!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        await host.Mock<IActivityStatusMessageSender>()
            .Received()
            .SendActivityStatusUpdateMessageAsync(
                Arg.Any<List<ClubMemberActivityStatus>>(), Arg.Any<string>(), "streak 6 · club missions 2", 3, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CheckGeoGuessrPlayerActivity_RecordsTheCheckTime_EvenWhenTheClubHasNoMembers()
    {
        // A check still ran even if the club is empty, so the recorded check time must advance —
        // otherwise the interval would never move on for a memberless club (there is no history to
        // derive it from).
        var clubId = Guid.NewGuid();
        var staleCheckTime = DateTimeOffset.UtcNow.AddDays(-30);

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Entities.Club.Create(clubId, $"club-{clubId:N}", level: 1, latestActivityCheckTime: staleCheckTime));
            await seed.SaveChangesAsync();
        }

        using var host = CreateActivityHost(clubId);
        ArrangeRoster(host, clubId); // empty roster

        var statuses = await host.SendAsync(new CheckGeoGuessrPlayerActivityCommand(clubId));

        statuses.Should().BeEmpty();

        await using var read = fixture.CreateDbContext();
        var club = await read.Clubs.AsNoTracking().SingleAsync(c => c.ClubId == clubId);
        club.LatestActivityCheckTime.Should().NotBeNull();
        club.LatestActivityCheckTime!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        club.LatestActivityCheckTime.Value.Should().BeAfter(staleCheckTime);
    }

    [Fact]
    public async Task CheckGeoGuessrPlayerActivity_CreatesTheClubAndSyncsMembers_WhenTheClubEntityIsMissing()
    {
        // The configured club was never synced (initial sync failed / hasn't run) and is checked
        // before any club sync. ClubMembers/ClubMemberHistoryEntries FK-require the club, so the check
        // must create it first; otherwise the member sync throws and the club is never checked.
        var clubId = Guid.NewGuid();
        var member = (userId: NewUserId(), nickname: NewNickname());

        // Nothing is seeded — no Club, no user, no member. The roster is the only source.
        using var host = CreateActivityHost(clubId);
        ArrangeRoster(host, clubId, BuildMemberDto(member.userId, member.nickname, xp: 600));

        await host.SendAsync(new CheckGeoGuessrPlayerActivityCommand(clubId));

        await using var read = fixture.CreateDbContext();
        var club = await read.Clubs.AsNoTracking().SingleOrDefaultAsync(c => c.ClubId == clubId);
        club.Should().NotBeNull("the check must create the configured club if it was never synced");
        club!.LatestActivityCheckTime.Should().NotBeNull();
        club.LatestActivityCheckTime!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        // The roster member was synced under the newly-created club and got a history snapshot.
        var syncedMember = await read.ClubMembers.AsNoTracking().SingleOrDefaultAsync(m => m.UserId == member.userId);
        syncedMember.Should().NotBeNull();
        syncedMember!.ClubId.Should().Be(clubId);
        (await read.ClubMemberHistoryEntries.AsNoTracking().CountAsync(h => h.UserId == member.userId))
            .Should().Be(1);
    }

    [Fact]
    public async Task CheckGeoGuessrPlayerActivity_UsesTheClubsCheckTimeForTheInterval_NotTheNewestHistory()
    {
        // Guards that the interval start comes from Club.LatestActivityCheckTime, not max(history):
        // the member joined AFTER the newest history entry but BEFORE the club's recorded check time,
        // so they only count as "new" (partial target) when the older club check time bounds the
        // interval. If the newest history timestamp were used, they would fall outside the interval
        // and not be flagged as a new member.
        var clubId = Guid.NewGuid();
        var clubCheckTime = DateTimeOffset.UtcNow.AddDays(-10);
        var newestHistory = DateTimeOffset.UtcNow.AddDays(-2);
        var joinedAt = DateTimeOffset.UtcNow.AddDays(-5); // between clubCheckTime and newestHistory
        var member = (userId: NewUserId(), nickname: NewNickname());

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Entities.Club.Create(clubId, $"club-{clubId:N}", level: 1, latestActivityCheckTime: clubCheckTime));
            var user = GeoGuessrUser.Create(member.userId, member.nickname);
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 500, joinedAt: joinedAt));
            // Newest history entry is more recent than the club's recorded check time.
            seed.Add(ClubMemberHistoryEntry.Create(member.userId, clubId, xp: 500, newestHistory));
            await seed.SaveChangesAsync();
        }

        using var host = CreateActivityHost(clubId);
        ArrangeRoster(host, clubId, BuildMemberDto(member.userId, member.nickname, xp: 500, joinedAt: joinedAt));

        var statuses = await host.SendAsync(new CheckGeoGuessrPlayerActivityCommand(clubId));

        var status = statuses.Single(s => s.UserId == member.userId);
        status.IndividualTargetReason.Should().Contain("New member",
            "the member joined within the interval bounded by the club's recorded check time");
    }

    [Fact]
    public async Task CheckGeoGuessrPlayerActivity_AveragesTheIntervalThatJustClosed()
    {
        // Regression for #236: the rollup phase reads the history table, so the snapshot this very
        // check records must already be persisted. It used to still sit unsaved in the change
        // tracker, so the average silently covered the N intervals BEFORE the newest one.
        var clubId = Guid.NewGuid();
        var member = (userId: NewUserId(), nickname: NewNickname());
        var lastCheck = DateTimeOffset.UtcNow.AddDays(-10);

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Entities.Club.Create(clubId, $"club-{clubId:N}", level: 1, latestActivityCheckTime: lastCheck));
            var user = GeoGuessrUser.Create(member.userId, member.nickname);
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 200, joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));
            // Cumulative snapshots → closed intervals of 60 XP (T-2) and 140 XP (T-1).
            seed.Add(ClubMemberHistoryEntry.Create(member.userId, clubId, xp: 0, DateTimeOffset.UtcNow.AddDays(-30)));
            seed.Add(ClubMemberHistoryEntry.Create(member.userId, clubId, xp: 60, DateTimeOffset.UtcNow.AddDays(-20)));
            seed.Add(ClubMemberHistoryEntry.Create(member.userId, clubId, xp: 200, lastCheck));
            await seed.SaveChangesAsync();
        }

        using var host = CreateActivityHost(clubId, averageXpTopN: 1, averageXpHistoryDepth: 2);
        // Roster XP 420 (+220 raw), but the feed shows 6 streak days = 120 rule XP plus a 100 XP board
        // bonus, which rule XP leaves out → the interval closing with this check (T-0) is worth 120.
        ArrangeRoster(host, clubId, BuildMemberDto(member.userId, member.nickname, xp: 420));
        ArrangeFeed(host, clubId, [
            .. Week(member.userId, streakDays: 6, missions: 0),
            ClubActivities.BoardBonus(member.userId, DateTimeOffset.UtcNow.AddDays(-1)),
        ]);

        await host.SendAsync(new CheckGeoGuessrPlayerActivityCommand(clubId));

        // Average over the last 2 intervals = (120 + 140) / 2 = 130 — NOT (140 + 60) / 2 = 100, and
        // not (220 + 140) / 2 with the bonus. Older snapshots without rule XP use the raw difference.
        await host.Mock<IActivityStatusMessageSender>()
            .Received()
            .SendAverageXpMessageAsync(
                Arg.Is<List<ClubMemberAverageXp>>(top =>
                    top!.Count == 1 && top[0].Nickname == member.nickname && top[0].AverageXp == 130),
                Arg.Any<List<ClubMemberAverageXp>>(),
                Arg.Any<string>(),
                2,
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClubMemberActivityReward_AnnouncesTheMvp_AndAssignsTheRole()
    {
        var mvpDiscordId = NewDiscordId();
        var mvp = (userId: NewUserId(), nickname: NewNickname());
        var runnerUp = (userId: NewUserId(), nickname: NewNickname());

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(GeoGuessrUser.Create(mvp.userId, mvp.nickname, mvpDiscordId));
            await seed.SaveChangesAsync();
        }

        using var host = new MediatorTestHost(fixture.ConnectionString);
        host.Mock<IDiscordServerRolesAccess>()
            .ReadMembersWithRoleAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var statuses = new List<ClubMemberActivityStatus>
        {
            new(mvp.nickname, mvp.userId, true, XpSinceLastUpdate: 1000, 0, false, 500, null),
            new(runnerUp.nickname, runnerUp.userId, true, XpSinceLastUpdate: 400, 0, false, 500, null),
        };

        await host.SendAsync(new ClubMemberActivityRewardCommand(statuses));

        await host.Mock<IDiscordMessageAccess>()
            .Received()
            .SendMessageAsync(Arg.Is<string>(m => m!.Contains("MVP")), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
        await host.Mock<IDiscordServerRolesAccess>()
            .Received()
            .AddRoleToMembersByUserIdsAsync(
                Arg.Is<IEnumerable<ulong>>(ids => ids!.Contains(mvpDiscordId)), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClubMemberActivityReward_DoesNotAnnounce_WhenNobodyGainedXp()
    {
        using var host = new MediatorTestHost(fixture.ConnectionString);
        host.Mock<IDiscordServerRolesAccess>()
            .ReadMembersWithRoleAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var statuses = new List<ClubMemberActivityStatus>
        {
            new(NewNickname(), NewUserId(), false, XpSinceLastUpdate: 0, 1, false, 500, null),
        };

        await host.SendAsync(new ClubMemberActivityRewardCommand(statuses));

        await host.Mock<IDiscordMessageAccess>()
            .DidNotReceive()
            .SendMessageAsync(Arg.Any<string>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RenderPlayerActivity_RendersTheChart_ForAMemberWithEnoughHistory()
    {
        var clubId = Guid.NewGuid();
        var userId = NewUserId();
        var nickname = NewNickname();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Entities.Club.Create(clubId, $"club-{clubId:N}", level: 1));
            var user = GeoGuessrUser.Create(userId, nickname);
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 900, joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 300, DateTimeOffset.UtcNow.AddDays(-20)));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 600, DateTimeOffset.UtcNow.AddDays(-10)));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 900, DateTimeOffset.UtcNow.AddDays(-1)));
            await seed.SaveChangesAsync();
        }

        using var host = CreateActivityHost(clubId);
        using var rendered = new MemoryStream([1, 2, 3]);
        host.Mock<IHistoryRenderer>()
            .RenderHistory(Arg.Any<List<int>>(), Arg.Any<List<DateTimeOffset>>(), Arg.Any<int>())
            .Returns(rendered);

        var result = await host.SendAsync(new RenderPlayerActivityQuery(userId, MaxNumHistoryEntries: 10, ClubId: null));

        result.Value.Plot.Should().BeSameAs(rendered);
        result.Value.Nickname.Should().Be(nickname);
        host.Mock<IHistoryRenderer>()
            .Received()
            .RenderHistory(Arg.Any<List<int>>(), Arg.Any<List<DateTimeOffset>>(), Arg.Any<int>());
    }

    [Fact]
    public async Task RenderPlayerActivity_FailsAsUnknown_ForAnUnknownPlayer()
    {
        using var host = new MediatorTestHost(fixture.ConnectionString);

        var result = await host.SendAsync(
            new RenderPlayerActivityQuery($"missing-{Guid.NewGuid():N}"[..20], MaxNumHistoryEntries: 10, ClubId: null));

        result.Error.Code.Should().Be("player_history.unknown_player");
    }
}
