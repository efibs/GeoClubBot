using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Infrastructure.OutputAdapters.DataAccess;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.UseCases.ClubMemberActivity;
using UseCases.UseCases.Excuses;
using Xunit;

namespace GeoClubBot.Tests.Integration.UseCases;

/// <summary>
/// Exercises the read-side club-member-activity use cases (average-XP leaderboard, club / player
/// statistics, last-check time, this-week activity) through the real MediatR pipeline. The history
/// and excuse data live in Postgres; the GeoGuessr activity feed is substituted.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ClubMemberActivityUseCaseIntegrationTests(PostgresFixture fixture)
{
    private static string NewUserId() => Guid.NewGuid().ToString("N")[..24];
    private static string NewNickname() => $"nick-{Guid.NewGuid():N}"[..30];

    private MediatorTestHost CreateHost() => new(fixture.ConnectionString);

    private MediatorTestHost CreateHost(Guid mainClubId) =>
        new(fixture.ConnectionString, services =>
            services.AddSingleton(Options.Create(new GeoGuessrConfiguration
            {
                SyncSchedule = "0 0 0 * * ?",
                ActivityNcfaToken = "x",
                UserProfileNcfaToken = "x",
                Clubs = [new GeoGuessrClubEntry { ClubId = mainClubId, NcfaToken = "x", IsMain = true }],
            })));

    private async Task<(string userId, string nickname)> SeedMemberWithHistoryAsync(Guid clubId)
    {
        var userId = NewUserId();
        var nickname = NewNickname();

        await using var seed = fixture.CreateDbContext();
        if (!seed.Clubs.Any(c => c.ClubId == clubId))
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
        }
        var user = GeoGuessrUser.Create(userId, nickname);
        seed.Add(user);
        seed.Add(ClubMember.Create(user, clubId, xp: 400, joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));
        seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 100, DateTimeOffset.UtcNow.AddDays(-20)));
        seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 250, DateTimeOffset.UtcNow.AddDays(-10)));
        seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 400, DateTimeOffset.UtcNow.AddDays(-1)));
        await seed.SaveChangesAsync();

        return (userId, nickname);
    }

    [Fact]
    public async Task CalculateAverageXp_AveragesTheXpDifferences()
    {
        var clubId = Guid.NewGuid();
        var (_, nickname) = await SeedMemberWithHistoryAsync(clubId);

        using var host = CreateHost();
        var leaderboard = await host.SendAsync(new CalculateAverageXpQuery(clubId, HistoryDepth: 2));

        // XP history (desc): 400, 250, 100 → diffs 150 and 150 → average 150.
        leaderboard.Should().ContainSingle(m => m.Nickname == nickname)
            .Which.AverageXp.Should().Be(150);
    }

    [Fact]
    public async Task PlayerStatistics_ComputesExactStatistics_OverChronologicalXpGains()
    {
        var clubId = Guid.NewGuid();
        var userId = NewUserId();
        var nickname = NewNickname();

        // XP snapshots in ascending time order: 100, 110, 160, 200, 230
        // → per-interval gains: 10, 50, 40, 30, sorted 10, 30, 40, 50.
        var earliest = DateTimeOffset.UtcNow.AddDays(-50);
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(userId, nickname);
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 230, joinedAt: earliest));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 100, earliest));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 110, earliest.AddDays(10)));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 160, earliest.AddDays(20)));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 200, earliest.AddDays(30)));
            seed.Add(ClubMemberHistoryEntry.Create(userId, clubId, xp: 230, earliest.AddDays(40)));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(Guid.NewGuid());
        var stats = await host.SendAsync(new PlayerStatisticsQuery(userId));

        // Exact values pin down every reduction (average/min/max/quartiles), the chronological
        // ordering, the gain calculation (a-b), and that HistorySince is the EARLIEST timestamp.
        stats.IsSuccess.Should().BeTrue();
        stats.Value.Nickname.Should().Be(nickname);
        stats.Value.NumHistoryEntries.Should().Be(4);                          // 5 snapshots → 4 gains
        stats.Value.HistorySince.Should().BeCloseTo(earliest, TimeSpan.FromSeconds(1));
        stats.Value.AveragePoints.Should().Be(32.5);                           // (10+50+40+30)/4
        stats.Value.MinPoints.Should().Be(10);
        stats.Value.FirstQuartilePoints.Should().Be(30);                       // sorted[count/4] = sorted[1]
        stats.Value.MedianPoints.Should().Be(40);                              // sorted[count/2] = sorted[2]
        stats.Value.ThirdQuartilePoints.Should().Be(50);                       // sorted[count*3/4] = sorted[3]
        stats.Value.MaxPoints.Should().Be(50);
    }

    [Fact]
    public async Task PlayerStatistics_FailsAsUnknown_ForAnUnknownUser()
    {
        using var host = CreateHost(Guid.NewGuid());

        var stats = await host.SendAsync(new PlayerStatisticsQuery($"missing-{Guid.NewGuid():N}"[..20]));

        stats.Error.Code.Should().Be("player_statistics.unknown_player");
    }

    [Fact]
    public async Task ClubStatistics_ComputesExactQuartiles_OverPerMemberAverages()
    {
        var mainClubId = Guid.NewGuid();

        // Five members, two snapshots each → each member's average is its single weekly gain.
        // Seeded unsorted on purpose so the handler's Order() is what produces the ascending
        // [20, 30, 40, 50, 200] sequence.
        var memberGains = new[] { 50, 20, 200, 40, 30 };
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(mainClubId, "Main", 1));
            foreach (var gain in memberGains)
            {
                var userId = AddMember(seed, mainClubId, latestXp: 1000 + gain);
                seed.Add(ClubMemberHistoryEntry.Create(userId, mainClubId, 1000, DateTimeOffset.UtcNow.AddDays(-12)));
                seed.Add(ClubMemberHistoryEntry.Create(userId, mainClubId, 1000 + gain, DateTimeOffset.UtcNow.AddDays(-5)));
            }
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(mainClubId);
        var stats = await host.SendAsync(new ClubStatisticsQuery());

        // Pins the per-member average, the ascending Order(), and every quartile/extremum.
        stats.IsSuccess.Should().BeTrue();
        stats.Value.ClubName.Should().Be("Main");
        stats.Value.AverageAveragePoints.Should().Be(68);                      // (20+30+40+50+200)/5
        stats.Value.MinAveragePoints.Should().Be(20);
        stats.Value.FirstQuartileAveragePoints.Should().Be(30);               // sorted[count/4] = sorted[1]
        stats.Value.MedianAveragePoints.Should().Be(40);                       // sorted[count/2] = sorted[2]
        stats.Value.ThirdQuartileAveragePoints.Should().Be(50);               // sorted[count*3/4] = sorted[3]
        stats.Value.MaxAveragePoints.Should().Be(200);
    }

    [Fact]
    public async Task ClubStatistics_AveragesSnapshotsChronologically_RegardlessOfStorageOrder()
    {
        var mainClubId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(mainClubId, "Main", 1));

            // Member A: snapshots 100 → 120 → 150 over time ⇒ gains 20, 30 ⇒ average 25.
            // Seeded out of order so the result is only correct if the handler orders by timestamp
            // rather than storage order.
            var memberA = AddMember(seed, mainClubId, latestXp: 150);
            seed.Add(ClubMemberHistoryEntry.Create(memberA, mainClubId, xp: 150, now.AddDays(-10)));
            seed.Add(ClubMemberHistoryEntry.Create(memberA, mainClubId, xp: 100, now.AddDays(-30)));
            seed.Add(ClubMemberHistoryEntry.Create(memberA, mainClubId, xp: 120, now.AddDays(-20)));

            // Member B: 200 → 260 ⇒ gain 60.
            var memberB = AddMember(seed, mainClubId, latestXp: 260);
            seed.Add(ClubMemberHistoryEntry.Create(memberB, mainClubId, xp: 260, now.AddDays(-5)));
            seed.Add(ClubMemberHistoryEntry.Create(memberB, mainClubId, xp: 200, now.AddDays(-15)));

            // Member C: a single snapshot, the week they joined in ⇒ no gain yet, left out.
            var memberC = AddMember(seed, mainClubId, latestXp: 90);
            seed.Add(ClubMemberHistoryEntry.Create(memberC, mainClubId, xp: 90, now.AddDays(-8)));

            // Member D left the club: their snapshots stay, but they are no member any more.
            var memberD = AddMember(seed, clubId: null, latestXp: 0);
            seed.Add(ClubMemberHistoryEntry.Create(memberD, mainClubId, xp: 0, now.AddDays(-20)));
            seed.Add(ClubMemberHistoryEntry.Create(memberD, mainClubId, xp: 1000, now.AddDays(-10)));

            // Member E rejoined 25 days ago (#554): only 0 → 40 → 100 counts ⇒ gains 40, 60 ⇒ 50.
            var memberE = AddMember(seed, mainClubId, latestXp: 100, joinedAt: now.AddDays(-25));
            seed.Add(ClubMemberHistoryEntry.Create(memberE, mainClubId, xp: 500, now.AddDays(-200)));
            seed.Add(ClubMemberHistoryEntry.Create(memberE, mainClubId, xp: 900, now.AddDays(-193)));
            seed.Add(ClubMemberHistoryEntry.Create(memberE, mainClubId, xp: 0, now.AddDays(-21)));
            seed.Add(ClubMemberHistoryEntry.Create(memberE, mainClubId, xp: 40, now.AddDays(-14)));
            seed.Add(ClubMemberHistoryEntry.Create(memberE, mainClubId, xp: 100, now.AddDays(-7)));

            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(mainClubId);
        var stats = await host.SendAsync(new ClubStatisticsQuery());

        // Per-member averages sorted: [25, 50, 60]. These hold only when each member's snapshots
        // are taken in chronological order and only within their current membership.
        stats.IsSuccess.Should().BeTrue();
        stats.Value.MinAveragePoints.Should().Be(25);
        stats.Value.MedianAveragePoints.Should().Be(50);
        stats.Value.MaxAveragePoints.Should().Be(60);
        stats.Value.AverageAveragePoints.Should().Be(45);                      // (25 + 50 + 60) / 3
    }

    /// <summary>Seeds a club member (with a linked user) and returns its user id.</summary>
    private static string AddMember(GeoClubBotDbContext seed, Guid? clubId, int latestXp, DateTimeOffset? joinedAt = null)
    {
        var userId = NewUserId();
        var user = GeoGuessrUser.Create(userId, NewNickname());
        seed.Add(user);
        seed.Add(ClubMember.Create(user, clubId, xp: latestXp, joinedAt: joinedAt ?? DateTimeOffset.UtcNow.AddMonths(-3)));
        return userId;
    }

    [Fact]
    public async Task GetLastCheckTime_ReturnsTheClubsRecordedCheckTime()
    {
        // The last check time is read from Club.LatestActivityCheckTime, which the activity check
        // records on every run (see CheckGeoGuessrPlayerActivityHandler).
        var mainClubId = Guid.NewGuid();
        var checkTime = DateTimeOffset.UtcNow.AddHours(-3);
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(mainClubId, $"club-{mainClubId:N}", 1, checkTime));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(mainClubId);
        var lastCheck = await host.SendAsync(new GetLastCheckTimeQuery());

        lastCheck.Should().NotBeNull();
        lastCheck!.Value.Should().BeCloseTo(checkTime, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task GetLastCheckTime_ReturnsNull_WhenTheClubWasNeverChecked()
    {
        var mainClubId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(mainClubId, $"club-{mainClubId:N}", 1));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(mainClubId);
        var lastCheck = await host.SendAsync(new GetLastCheckTimeQuery());

        lastCheck.Should().BeNull();
    }

    [Fact]
    public async Task ReadRelevantExcuses_ShowsRecentlyEndedExcuse_UsingTheClubsLastCheckTime()
    {
        // Reproduces issue #200: an excuse that ended after the last activity check but before "now"
        // overlaps the current activity-check interval and must still be listed as a previous excuse.
        // The regression was that GetLastCheckTimeQuery read the never-persisted
        // Club.LatestActivityCheckTime, always returned null, and so every previous excuse was hidden.
        var mainClubId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var userId = NewUserId();
        var nickname = NewNickname();

        await using (var seed = fixture.CreateDbContext())
        {
            // The last check ran two days ago.
            seed.Add(Club.Create(mainClubId, $"club-{mainClubId:N}", 1, now.AddDays(-2)));
            var user = GeoGuessrUser.Create(userId, nickname);
            seed.Add(user);
            var member = ClubMember.Create(user, mainClubId, xp: 400, joinedAt: now.AddMonths(-3));
            // Excuse ended yesterday: after the last check (-2 days), before now.
            member.Excuses.Add(ClubMemberExcuse.Create(userId, now.AddDays(-4), now.AddDays(-1)));
            seed.Add(member);
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(mainClubId);

        // Mirror ActivityExcuseModule.ReadRelevantExcusesAsync: resolve the last check time, then query.
        var lastCheck = await host.SendAsync(new GetLastCheckTimeQuery());
        lastCheck.Should().NotBeNull("the club recorded a check time, so it must be returned");

        var result = await host.SendAsync(new ReadRelevantExcusesQuery(7, lastCheck));

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Contain(r => r.MemberNickname == nickname && r.IsPrevious,
            "the excuse ended within the current activity-check interval [lastCheck, now]");
    }

    [Fact]
    public async Task GetActivityThisWeek_ReturnsZero_WhenUserHasNoMembership()
    {
        using var host = CreateHost(Guid.NewGuid());

        var activity = await host.SendAsync(new GetActivityThisWeekQuery(NewUserId()));

        activity.TotalXp.Should().Be(0);
    }

    [Fact]
    public async Task GetActivityThisWeek_SumsTheMembersActivities()
    {
        var clubId = Guid.NewGuid();
        var userId = NewUserId();
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(userId, NewNickname());
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(Guid.NewGuid());
        host.Mock<IGeoGuessrActivityReader>()
            .ReadActivitiesSinceAsync(clubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ReadClubActivitiesItemDto>)
            [
                ClubActivities.BoardMission(userId),
            ]);

        var activity = await host.SendAsync(new GetActivityThisWeekQuery(userId));

        activity.TotalXp.Should().Be(20);
        activity.BoardMissions.Should().Be(1);
        // Member joined 3 months ago, so it did NOT join during the current week.
        activity.JoinedInPeriod.Should().BeFalse();
    }

    [Fact]
    public async Task GetActivityThisWeek_FlagsJoinedThisWeek_WhenMemberJoinedToday()
    {
        var clubId = Guid.NewGuid();
        var userId = NewUserId();
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(userId, NewNickname());
            seed.Add(user);
            // Joined just now → JoinedAt >= start-of-week, so JoinedThisWeek must be true.
            seed.Add(ClubMember.Create(user, clubId, xp: 0, joinedAt: DateTimeOffset.UtcNow));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(Guid.NewGuid());
        host.Mock<IGeoGuessrActivityReader>()
            .ReadActivitiesSinceAsync(clubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ReadClubActivitiesItemDto>)[]);

        var activity = await host.SendAsync(new GetActivityThisWeekQuery(userId));

        activity.JoinedInPeriod.Should().BeTrue();
    }

    [Fact]
    public async Task GetActivityLastDays_ReturnsZero_WhenUserHasNoMembership()
    {
        using var host = CreateHost(Guid.NewGuid());

        var activity = await host.SendAsync(new GetActivityLastDaysQuery(NewUserId(), DaysBack: 14));

        activity.TotalXp.Should().Be(0);
        activity.Days.Should().HaveCount(14);
    }

    [Fact]
    public async Task GetActivityLastDays_SumsActivities_AndMarksCompletedDays()
    {
        var clubId = Guid.NewGuid();
        var userId = NewUserId();
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(userId, NewNickname());
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(Guid.NewGuid());
        // Today has the streak and a board mission; three days ago a mission alone; a partial-XP
        // entry sums into the total without marking anything.
        host.Mock<IGeoGuessrActivityReader>()
            .ReadActivitiesSinceAsync(clubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ReadClubActivitiesItemDto>)
            [
                ClubActivities.BoardMission(userId),
                ClubActivities.Challenge(userId),
                ClubActivities.BoardMission(userId, DateTimeOffset.UtcNow.AddDays(-3)),
                ClubActivities.Untyped(userId, xpReward: 5, recordedAt: DateTimeOffset.UtcNow.AddDays(-1)),
                ClubActivities.BoardBonus(userId, DateTimeOffset.UtcNow.AddDays(-2)),
            ]);

        var activity = await host.SendAsync(new GetActivityLastDaysQuery(userId, DaysBack: 7));

        activity.TotalXp.Should().Be(165);
        activity.Days.Should().HaveCount(7);
        activity.NumChallengeDaysDone.Should().Be(1);
        activity.BoardMissions.Should().Be(2);
        activity.BoardClearBonusXp.Should().Be(100);
        activity.Days.Count(d => d.BoardMissions > 0).Should().Be(2);
    }

    [Fact]
    public async Task GetActivityLastDays_ProducesExactlyDaysBackSlots()
    {
        var clubId = Guid.NewGuid();
        var userId = NewUserId();
        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(userId, NewNickname());
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));
            await seed.SaveChangesAsync();
        }

        using var host = CreateHost(Guid.NewGuid());
        host.Mock<IGeoGuessrActivityReader>()
            .ReadActivitiesSinceAsync(clubId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ReadClubActivitiesItemDto>)[]);

        var activity = await host.SendAsync(new GetActivityLastDaysQuery(userId, DaysBack: 14));

        activity.Days.Should().HaveCount(14);
    }

    [Fact]
    public async Task GetActivityLastDays_RejectsOutOfRangeDaysBack()
    {
        using var host = CreateHost(Guid.NewGuid());

        var act = () => host.SendAsync(new GetActivityLastDaysQuery(NewUserId(), DaysBack: 15));

        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
    }

    [Fact]
    public async Task ActivityLeaderboard_ReturnsTheRankedMembers_ForTheGivenClub()
    {
        var clubId = Guid.NewGuid();
        var (_, nickname) = await SeedMemberWithHistoryAsync(clubId);
        var clubName = $"club-{clubId:N}";

        using var host = CreateHost(Guid.NewGuid());
        var result = await host.SendAsync(new GetActivityLeaderboardQuery(clubId, HistoryDepth: 2));

        result.ClubName.Should().Be(clubName);
        result.Leaderboard.Should().NotBeNull();
        result.Leaderboard!.Should().Contain(m => m.Nickname == nickname);
    }

    /// <summary>
    /// Seeds a member whose <em>current</em> club is <paramref name="currentClubId"/> (which may be
    /// null = no longer in any club) but whose history rows are tagged with <paramref name="historyClubId"/>
    /// — i.e. they earned that XP while still in that club before switching/leaving.
    /// </summary>
    private async Task<string> SeedMemberWithHistoryTaggedAsync(
        string nickname, Guid? currentClubId, Guid historyClubId, params int[] xps)
    {
        var userId = NewUserId();

        await using var seed = fixture.CreateDbContext();
        foreach (var c in new[] { currentClubId, historyClubId }.OfType<Guid>().Distinct())
        {
            if (!seed.Clubs.Any(x => x.ClubId == c))
            {
                seed.Add(Club.Create(c, $"club-{c:N}", 1));
            }
        }

        var user = GeoGuessrUser.Create(userId, nickname);
        seed.Add(user);
        seed.Add(ClubMember.Create(user, currentClubId, xp: xps[^1], joinedAt: DateTimeOffset.UtcNow.AddMonths(-3)));

        var timestamp = DateTimeOffset.UtcNow.AddDays(-5 * xps.Length);
        foreach (var xp in xps)
        {
            seed.Add(ClubMemberHistoryEntry.Create(userId, historyClubId, xp, timestamp));
            timestamp = timestamp.AddDays(5);
        }

        await seed.SaveChangesAsync();
        return userId;
    }

    [Fact]
    public async Task CalculateAverageXp_ExcludesAFormerMember_WhoSwitchedToAnotherClub()
    {
        var clubA = Guid.NewGuid();
        var clubB = Guid.NewGuid();

        var currentNickname = NewNickname();
        var formerNickname = NewNickname();

        // Currently in club A, earned their XP in club A.
        await SeedMemberWithHistoryTaggedAsync(currentNickname, currentClubId: clubA, historyClubId: clubA, 100, 250, 400);
        // Earned XP in club A but has since switched to club B — must NOT appear in club A's averages.
        await SeedMemberWithHistoryTaggedAsync(formerNickname, currentClubId: clubB, historyClubId: clubA, 100, 300, 500);

        using var host = CreateHost();
        var leaderboard = await host.SendAsync(new CalculateAverageXpQuery(clubA, HistoryDepth: 2));

        leaderboard.Should().Contain(m => m.Nickname == currentNickname);
        leaderboard.Should().NotContain(m => m.Nickname == formerNickname,
            "a member who switched to another club is no longer in club A");
    }

    [Fact]
    public async Task CalculateAverageXp_ExcludesAFormerMember_WhoLeftAllClubs()
    {
        var clubA = Guid.NewGuid();

        var currentNickname = NewNickname();
        var leaverNickname = NewNickname();

        await SeedMemberWithHistoryTaggedAsync(currentNickname, currentClubId: clubA, historyClubId: clubA, 100, 250, 400);
        // No current club (left entirely) but history is still tagged with club A.
        await SeedMemberWithHistoryTaggedAsync(leaverNickname, currentClubId: null, historyClubId: clubA, 100, 300, 500);

        using var host = CreateHost();
        var leaderboard = await host.SendAsync(new CalculateAverageXpQuery(clubA, HistoryDepth: 2));

        leaderboard.Should().Contain(m => m.Nickname == currentNickname);
        leaderboard.Should().NotContain(m => m.Nickname == leaverNickname,
            "a member who left all clubs is no longer in club A");
    }
}
