using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.Strikes;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.Strikes;

public sealed class GetMemberStrikesAndExcusesHandlerTests
{
    private const string UserId = "user-1";
    private static readonly Guid StrictClubId = Guid.NewGuid();
    private static readonly Guid DefaultClubId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    // What ActivityCheckerConfigurationBuilder sets.
    private static readonly TimeSpan Decay = TimeSpan.FromDays(60);

    private readonly IClubMemberRepository _members = Substitute.For<IClubMemberRepository>();
    private readonly IStrikesRepository _strikes = Substitute.For<IStrikesRepository>();
    private readonly IExcusesRepository _excuses = Substitute.For<IExcusesRepository>();

    public GetMemberStrikesAndExcusesHandlerTests()
    {
        _strikes.ReadStrikesByMemberUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns([]);
        _excuses.ReadExcusesByMemberUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns([]);
    }

    [Fact]
    public async Task TheLimit_IsTheMembersClubs()
    {
        (await LimitInAsync(StrictClubId)).Should().Be(1);
        (await LimitInAsync(DefaultClubId)).Should().Be(4);
        (await LimitInAsync(null)).Should().Be(4, "someone in no club gets the general limit");
    }

    [Fact]
    public async Task RevokedAndExpiredStrikes_AreLeftOut_AndTheNextToExpireComesFirst()
    {
        var revoked = ClubMemberStrike.Create(UserId, Now.AddDays(-1));
        revoked.Revoke();
        _strikes.ReadStrikesByMemberUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns(
        [
            ClubMemberStrike.Create(UserId, Now.AddDays(-5)),
            revoked,
            ClubMemberStrike.Create(UserId, Now - Decay - TimeSpan.FromSeconds(1)),
            ClubMemberStrike.Create(UserId, Now - Decay)
        ]);

        var own = await HandleAsync();

        own.ActiveStrikes.Should().Equal(
            new ActiveStrike(Now - Decay, Now),
            new ActiveStrike(Now.AddDays(-5), Now.AddDays(-5) + Decay));
    }

    [Fact]
    public async Task PastExcuses_AreLeftOut_AndTheEarliestComesFirst()
    {
        _excuses.ReadExcusesByMemberUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns(
        [
            ClubMemberExcuse.Create(UserId, Now.AddDays(3), Now.AddDays(4)),
            ClubMemberExcuse.Create(UserId, Now.AddDays(-3), Now.AddSeconds(-1)),
            ClubMemberExcuse.Create(UserId, Now.AddDays(-3), Now)
        ]);

        var own = await HandleAsync();

        own.Excuses.Should().Equal(
            new TimeRange(Now.AddDays(-3), Now),
            new TimeRange(Now.AddDays(3), Now.AddDays(4)));
    }

    private async Task<int> LimitInAsync(Guid? clubId)
    {
        _members.ReadClubMemberByUserIdAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(ClubMember.Create(GeoGuessrUser.Create(UserId, "Nick"), clubId, 0, Now.AddYears(-1)));

        return (await HandleAsync()).MaxNumStrikes;
    }

    private Task<MemberStrikesAndExcuses> HandleAsync() =>
        new GetMemberStrikesAndExcusesHandler(
                _members, _strikes, _excuses,
                Options.Create(new Configuration.GeoGuessrConfiguration
                {
                    SyncSchedule = "0 0 0 * * ?",
                    ActivityNcfaToken = "x",
                    UserProfileNcfaToken = "x",
                    Clubs =
                    [
                        new Configuration.GeoGuessrClubEntry { ClubId = StrictClubId, NcfaToken = "x", IsMain = true, MaxNumStrikes = 1 },
                        new Configuration.GeoGuessrClubEntry { ClubId = DefaultClubId, NcfaToken = "x" }
                    ]
                }),
                new ActivityCheckerConfigurationBuilder().WithMaxNumStrikes(4).BuildOptions(),
                new FakeTimeProvider(Now))
            .Handle(new GetMemberStrikesAndExcusesQuery(UserId), CancellationToken.None);
}
