using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using NSubstitute;
using UseCases.OutputPorts.Projections;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.ClubMemberActivity;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ClubMemberActivity;

public sealed class ActivityStatisticsHandlersTests
{
    private const string Nickname = "Player1";
    private const string UserId = "user-1";

    private static readonly Guid ClubId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly IClubRepository _clubs = Substitute.For<IClubRepository>();
    private readonly IClubMemberRepository _clubMembers = Substitute.For<IClubMemberRepository>();
    private readonly IHistoryRepository _history = Substitute.For<IHistoryRepository>();

    private ActivityStatisticsHandlers CreateHandler() =>
        new(_clubs, _clubMembers, _history, new GeoGuessrConfigurationBuilder().WithClub(ClubId).BuildOptions());

    private static ClubMemberHistoryEntry Entry(string userId, int week, int xp) =>
        ClubMemberHistoryEntry.Create(userId, ClubId, xp, Start.AddDays(7 * week));

    private static HistoryEntryProjection Projection(string userId, int week, int xp, DateTimeOffset? joinedAt = null) =>
        new(userId, xp, Start.AddDays(7 * week), userId, joinedAt ?? Start);

    private void ClubHistoryIs(params HistoryEntryProjection[] entries) =>
        _history.ReadHistoryEntryProjectionsByClubIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns([.. entries]);

    private void ClubExists() =>
        _clubs.ReadClubByIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns(global::Entities.Club.Create(ClubId, "Main", 1));

    private void MemberExists(Guid? clubId, DateTimeOffset? joinedAt = null) =>
        _clubMembers.ReadClubMemberByUserIdAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new ClubMemberBuilder().WithUserId(UserId).WithNickname(Nickname).InClub(clubId).JoinedAt(joinedAt ?? Start).Build());

    private void PlayerHistoryIs(params ClubMemberHistoryEntry[] entries) =>
        _history.ReadHistoryEntriesByUserIdAsync(UserId, ClubId, Arg.Any<CancellationToken>())
            .Returns([.. entries]);

    // ---- Club -------------------------------------------------------------

    [Fact]
    public async Task Club_UnknownClub_HasNoStatistics()
    {
        _clubs.ReadClubByIdAsync(ClubId, Arg.Any<CancellationToken>()).Returns((global::Entities.Club?)null);

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Error.Code.Should().Be("club_statistics.unknown_club");
    }

    [Fact]
    public async Task Club_WithoutHistory_HasNoStatistics()
    {
        ClubExists();
        ClubHistoryIs();

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Error.Code.Should().Be("club_statistics.no_history");
        stats.Error.Message.Should().Contain("Main");
    }

    [Fact]
    public async Task Club_AveragesEachMembersGains_AndSummarisesThoseAverages()
    {
        ClubExists();
        // Unordered on purpose, like the repository: gains only telescope in chronological order.
        // Averages per member, sorted: 10, 20, 30, 40, 50.
        ClubHistoryIs(
            Projection("a", 1, 20), Projection("a", 0, 10), Projection("a", 2, 30),
            Projection("b", 0, 20), Projection("b", 1, 40), Projection("b", 2, 60),
            Projection("c", 1, 60), Projection("c", 0, 30), Projection("c", 2, 90),
            Projection("d", 0, 40), Projection("d", 1, 80), Projection("d", 2, 120),
            Projection("e", 1, 100), Projection("e", 0, 50), Projection("e", 2, 150));

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Value.Should().Be(new ClubStatistics("Main", 5, 30, 10, 20, 30, 40, 50));
    }

    [Fact]
    public async Task Club_TakesTheSnapshotsInChronologicalOrder()
    {
        ClubExists();
        ClubHistoryIs(Projection("a", 2, 90), Projection("a", 0, 30), Projection("a", 1, 70));

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Value.AverageAveragePoints.Should().Be(30);
    }

    [Fact]
    public async Task Club_LeavesOutAMembersSingleSnapshot_AsTheWeekTheyJoinedIsNoGain()
    {
        ClubExists();
        ClubHistoryIs(Projection("a", 0, 10), Projection("a", 1, 30), Projection("new", 1, 500));

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Value.Should().Be(new ClubStatistics("Main", 1, 20, 20, 20, 20, 20, 20));
    }

    [Fact]
    public async Task Club_CountsOnlyTheCurrentMembership_OfAMemberWhoRejoined()
    {
        // #554: the snapshots of an earlier membership stay in the club's history.
        ClubExists();
        var rejoined = Start.AddDays(7 * 9.5);
        ClubHistoryIs(
            Projection("a", 0, 240, rejoined), Projection("a", 1, 380, rejoined),
            Projection("a", 10, 0, rejoined), Projection("a", 11, 100, rejoined), Projection("a", 12, 300, rejoined));

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Value.AverageAveragePoints.Should().Be(150);
    }

    [Fact]
    public async Task Club_ReadsTheHistoryOfTheMainClub()
    {
        ClubExists();
        ClubHistoryIs(Projection("a", 0, 10), Projection("a", 1, 20));

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(), CancellationToken.None);

        stats.Value.ClubName.Should().Be("Main");
    }

    [Fact]
    public async Task Club_Chosen_IsReadInsteadOfTheMainClub()
    {
        var otherClubId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        ClubExists();
        ClubHistoryIs(Projection("a", 0, 10), Projection("a", 1, 20));
        _clubs.ReadClubByIdAsync(otherClubId, Arg.Any<CancellationToken>())
            .Returns(global::Entities.Club.Create(otherClubId, "Second", 1));
        _history.ReadHistoryEntryProjectionsByClubIdAsync(otherClubId, Arg.Any<CancellationToken>())
            .Returns([Projection("b", 0, 100), Projection("b", 1, 170)]);

        var stats = await CreateHandler().Handle(new ClubStatisticsQuery(otherClubId), CancellationToken.None);

        stats.Value.Should().Be(new ClubStatistics("Second", 1, 70, 70, 70, 70, 70, 70));
    }

    // ---- Player -----------------------------------------------------------

    [Fact]
    public async Task Player_Unknown_HasNoStatistics()
    {
        _clubMembers.ReadClubMemberByUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns((ClubMember?)null);

        var stats = await CreateHandler().Handle(new PlayerStatisticsQuery(UserId), CancellationToken.None);

        stats.Error.Code.Should().Be("player_statistics.unknown_player");
    }

    [Fact]
    public async Task Player_WhoLeftTheClub_IsToldTheyAreNotInAClub()
    {
        // #162: they were reported as "not being tracked", though their history is kept.
        MemberExists(clubId: null);

        var stats = await CreateHandler().Handle(new PlayerStatisticsQuery(UserId), CancellationToken.None);

        stats.Error.Code.Should().Be("player_statistics.not_in_a_club");
        stats.Error.Message.Should().Contain("not in a club at the moment");
    }

    [Fact]
    public async Task Player_WithoutHistory_IsAllZeros_ButNamed()
    {
        MemberExists(ClubId);
        PlayerHistoryIs();

        var stats = await CreateHandler().Handle(new PlayerStatisticsQuery(UserId), CancellationToken.None);

        stats.Value.Should().BeEquivalentTo(
            new PlayerStatistics(Nickname, default, 0, 0, 0, 0, 0, 0, 0),
            options => options.Excluding(s => s.HistorySince));
        stats.Value.HistorySince.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Player_WithASingleSnapshot_HasNoGainsYet()
    {
        // Every new member has exactly this after their first weekly check.
        MemberExists(ClubId);
        PlayerHistoryIs(Entry("a", 0, 500));

        var stats = await CreateHandler().Handle(new PlayerStatisticsQuery(UserId), CancellationToken.None);

        stats.Value.Should().Be(new PlayerStatistics(Nickname, Start, 0, 0, 0, 0, 0, 0, 0));
    }

    [Fact]
    public async Task Player_SummarisesTheGainsBetweenSnapshots()
    {
        MemberExists(ClubId);
        // Gains in time order: 40, 10, 20, 30. The quartiles are taken from them sorted by size (#636).
        PlayerHistoryIs(Entry("a", 3, 170), Entry("a", 0, 100), Entry("a", 4, 200), Entry("a", 1, 140), Entry("a", 2, 150));

        var stats = await CreateHandler().Handle(new PlayerStatisticsQuery(UserId), CancellationToken.None);

        stats.Value.Should().Be(new PlayerStatistics(Nickname, Start, 4, 25, 10, 20, 30, 40, 40));
    }

    [Fact]
    public async Task Player_WhoRejoined_HasOnlyTheGainsOfTheCurrentMembership()
    {
        // #554: Sany's April snapshots in the club were compared with the one after rejoining.
        var rejoined = Start.AddDays(7 * 9.5);
        MemberExists(ClubId, rejoined);
        PlayerHistoryIs(Entry("a", 0, 240), Entry("a", 1, 380), Entry("a", 10, 0), Entry("a", 11, 100), Entry("a", 12, 160));

        var stats = await CreateHandler().Handle(new PlayerStatisticsQuery(UserId), CancellationToken.None);

        stats.Value.Should().Be(new PlayerStatistics(Nickname, Start.AddDays(70), 2, 80, 60, 60, 100, 100, 100));
    }
}
