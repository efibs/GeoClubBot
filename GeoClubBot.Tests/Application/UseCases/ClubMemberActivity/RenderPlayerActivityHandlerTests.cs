using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using NSubstitute;
using UseCases.OutputPorts.Rendering;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.ClubMemberActivity;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ClubMemberActivity;

public sealed class RenderPlayerActivityHandlerTests
{
    private const string Nickname = "Player1";
    private const string UserId = "user-1";
    private const string ClubName = "Main";
    private const int DefaultMinXp = 100;

    private static readonly Guid ClubId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Joined = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly IClubRepository _clubs = Substitute.For<IClubRepository>();
    private readonly IClubMemberRepository _clubMembers = Substitute.For<IClubMemberRepository>();
    private readonly IHistoryRepository _history = Substitute.For<IHistoryRepository>();
    private readonly IHistoryRenderer _renderer = Substitute.For<IHistoryRenderer>();
    private readonly MemoryStream _chart = new();
    private readonly GeoGuessrConfigurationBuilder _geoGuessr = new();

    private List<int>? _values;
    private List<DateTimeOffset>? _timestamps;
    private int? _target;

    public RenderPlayerActivityHandlerTests()
    {
        _renderer.RenderHistory(Arg.Any<List<int>>(), Arg.Any<List<DateTimeOffset>>(), Arg.Any<int>())
            .Returns(call =>
            {
                _values = call.ArgAt<List<int>>(0);
                _timestamps = call.ArgAt<List<DateTimeOffset>>(1);
                _target = call.ArgAt<int>(2);
                return _chart;
            });
        _clubs.ReadClubByIdAsync(ClubId, Arg.Any<CancellationToken>())
            .Returns(global::Entities.Club.Create(ClubId, ClubName, 1));
    }

    private Task<Result<PlayerHistoryPlot>> HandleAsync(int maxEntries = 10, Guid? clubId = null) =>
        new RenderPlayerActivityHandler(
                _clubs,
                _clubMembers,
                _history,
                _renderer,
                _geoGuessr.WithClub(ClubId, minXp: 40).BuildOptions(),
                new ActivityCheckerConfigurationBuilder().WithMinXp(DefaultMinXp).BuildOptions())
            .Handle(new RenderPlayerActivityQuery(UserId, maxEntries, clubId), CancellationToken.None);

    private void Member(Guid? clubId, DateTimeOffset? joinedAt = null) =>
        _clubMembers.ReadClubMemberByUserIdAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new ClubMemberBuilder().WithUserId(UserId).WithNickname(Nickname).InClub(clubId).JoinedAt(joinedAt ?? Joined).Build());

    private static ClubMemberHistoryEntry Snapshot(int week, int xp) =>
        ClubMemberHistoryEntry.Create(UserId, ClubId, xp, Joined.AddDays(7 * week));

    private void History(params ClubMemberHistoryEntry[] entries) =>
        _history.ReadHistoryEntriesByUserIdAsync(UserId, ClubId, Arg.Any<CancellationToken>())
            .Returns([.. entries]);

    [Fact]
    public async Task UnknownMember_HasNoChart()
    {
        _clubMembers.ReadClubMemberByUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns((ClubMember?)null);

        var result = await HandleAsync(clubId: ClubId);

        result.Error.Code.Should().Be("player_history.unknown_player");
        await _history.DidNotReceiveWithAnyArgs().ReadHistoryEntriesByUserIdAsync(default!, default);
    }

    [Fact]
    public async Task UnknownClub_HasNoChart()
    {
        Member(ClubId);

        var result = await HandleAsync(clubId: Guid.NewGuid());

        result.Error.Code.Should().Be("player_history.unknown_club");
    }

    [Fact]
    public async Task FormerMember_WithoutAClubName_IsToldTheyAreNotInAClub()
    {
        // #162: "not being tracked" was wrong — their history is kept, in the club they left.
        Member(clubId: null);

        var result = await HandleAsync();

        result.Error.Code.Should().Be("player_history.not_in_a_club");
        result.Error.Message.Should().Contain("not in a club at the moment").And.Contain("club option");
        await _history.DidNotReceiveWithAnyArgs().ReadHistoryEntriesByUserIdAsync(default!, default);
    }

    [Fact]
    public async Task TheWeekTheyJoinedIsNoBar_SoOneSnapshotIsNotEnough()
    {
        // #554: it was drawn from a made-up 0 XP snapshot at the join, usually over a partial week.
        Member(ClubId);
        History(Snapshot(1, 70));

        var result = await HandleAsync();

        result.Error.Code.Should().Be("player_history.not_enough_history");
        _renderer.DidNotReceiveWithAnyArgs().RenderHistory(default!, default!, default);
    }

    [Fact]
    public async Task ABarIsTheGainBetweenTwoSnapshotsSinceJoining()
    {
        Member(ClubId);
        History(Snapshot(1, 70), Snapshot(2, 100));

        var chart = await HandleAsync();

        chart.Value.Plot.Should().BeSameAs(_chart);
        chart.Value.Nickname.Should().Be(Nickname);
        _values.Should().Equal(30);
        _timestamps.Should().Equal(Joined.AddDays(7), Joined.AddDays(14));
    }

    [Fact]
    public async Task AMemberWhoRejoined_IsShownOnlyTheirCurrentMembership()
    {
        // #554: the snapshots of an earlier membership of the club are kept.
        Member(ClubId, joinedAt: Joined.AddDays(7 * 9.5));
        History(Snapshot(0, 240), Snapshot(1, 380), Snapshot(10, 0), Snapshot(11, 100), Snapshot(12, 160));

        await HandleAsync(clubId: ClubId);

        _values.Should().Equal(100, 60);
        _timestamps.Should().Equal(Joined.AddDays(70), Joined.AddDays(77), Joined.AddDays(84));
    }

    [Fact]
    public async Task BarsAreTheGainsBetweenSnapshots_InTimeOrder()
    {
        Member(ClubId);
        History(Snapshot(3, 150), Snapshot(1, 40), Snapshot(2, 100));

        await HandleAsync();

        _values.Should().Equal(60, 50);
    }

    [Fact]
    public async Task OnlyTheNewestEntriesAreShown()
    {
        Member(ClubId);
        History(Snapshot(1, 10), Snapshot(2, 30), Snapshot(3, 60));

        await HandleAsync(maxEntries: 2);

        _values.Should().Equal(20, 30);
        _timestamps.Should().Equal(Joined.AddDays(7), Joined.AddDays(14), Joined.AddDays(21));
    }

    [Fact]
    public async Task TargetIsTheMembersClubMinimum()
    {
        Member(ClubId);
        History(Snapshot(1, 70), Snapshot(2, 100));

        await HandleAsync();

        _target.Should().Be(40);
    }

    [Fact]
    public async Task TargetFallsBackToTheDefault_ForAClubThatIsNoLongerConfigured()
    {
        var otherClub = Guid.NewGuid();
        Member(otherClub);
        _history.ReadHistoryEntriesByUserIdAsync(UserId, otherClub, Arg.Any<CancellationToken>())
            .Returns([Snapshot(1, 70), Snapshot(2, 100)]);

        await HandleAsync();

        _target.Should().Be(DefaultMinXp);
    }

    [Fact]
    public async Task FormerMember_CanStillBeLookedUpInTheirOldClub()
    {
        // Their join time belongs to no membership of that club, so its history is shown as recorded.
        Member(clubId: null, joinedAt: Joined.AddDays(100));
        History(Snapshot(1, 70), Snapshot(2, 100));

        var chart = await HandleAsync(clubId: ClubId);

        chart.Value.Plot.Should().BeSameAs(_chart);
        _values.Should().Equal(30);
        _target.Should().Be(DefaultMinXp);
    }
}
