using Entities;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.GeoGuessrAccountLinking;

/// <summary>Admins see names instead of ids (#640).</summary>
public sealed class AccountLinkingNamesHandlerTests
{
    private readonly IGeoGuessrUserRepository _users = Substitute.For<IGeoGuessrUserRepository>();
    private readonly IGeoGuessrUserProfileReader _profiles = Substitute.For<IGeoGuessrUserProfileReader>();
    private readonly IAccountLinkingRequestRepository _requests = Substitute.For<IAccountLinkingRequestRepository>();
    private readonly IDiscordGuildMembershipAccess _membership = Substitute.For<IDiscordGuildMembershipAccess>();
    private readonly ISender _mediator = Substitute.For<ISender>();

    public AccountLinkingNamesHandlerTests()
    {
        _users.ReadUserByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((GeoGuessrUser?)null);
        _membership.GetDisplayNames(Arg.Any<IReadOnlyCollection<ulong>>())
            .Returns(new Dictionary<ulong, string> { [1] = "Ann" });
    }

    private ReadGeoGuessrNicknamesHandler Nicknames() =>
        new(_users, _profiles, NullLogger<ReadGeoGuessrNicknamesHandler>.Instance);

    [Fact]
    public async Task Nicknames_ComeFromTheBotsOwnRecords_BeforeAskingGeoGuessr()
    {
        _users.ReadUserByUserIdAsync("known", Arg.Any<CancellationToken>()).Returns(GeoGuessrUser.Create("known", "AnnGeo"));

        var names = await Nicknames().Handle(new(["known"]), CancellationToken.None);

        names.Should().Equal(new Dictionary<string, string> { ["known"] = "AnnGeo" });
        await _profiles.DidNotReceive().ReadUserProfileAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Nicknames_LeaveOutWhoeverCannotBeRead_AndKeepTheOthers()
    {
        var profile = (UserDto)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(UserDto));
        profile.Nick = "BenGeo";
        _profiles.ReadUserProfileAsync("new", Arg.Any<CancellationToken>()).Returns(profile);
        _profiles.ReadUserProfileAsync("gone", Arg.Any<CancellationToken>()).Returns((UserDto?)null);
        _profiles.ReadUserProfileAsync("broken", Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException());
        _profiles.ReadUserProfileAsync("slow", Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException());

        var names = await Nicknames().Handle(new(["broken", "slow", "gone", "new"]), CancellationToken.None);

        names.Should().Equal(new Dictionary<string, string> { ["new"] = "BenGeo" });
    }

    [Fact]
    public async Task OpenRequests_CarryBothNames_AndNullWhereThereIsNone()
    {
        _requests.ReadAllRequestsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            GeoGuessrAccountLinkingRequest.Create(1, "a", "pw"),
            GeoGuessrAccountLinkingRequest.Create(2, "b", "pw"),
        ]);
        _mediator.Send(Arg.Any<ReadGeoGuessrNicknamesQuery>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["a"] = "AnnGeo" });

        var open = await new ReadOpenAccountLinkingRequestsQueryHandler(_requests, _membership, _mediator)
            .Handle(new ReadOpenAccountLinkingRequestsQuery(), CancellationToken.None);

        open.Should().Equal(
            new OpenAccountLinkingRequest(1, "Ann", "a", "AnnGeo"),
            new OpenAccountLinkingRequest(2, null, "b", null));
    }

    [Fact]
    public async Task LinkedAccounts_AreSortedByNickname_AlsoThoseNotOnTheServer()
    {
        _users.ReadAllLinkedUsersAsync(Arg.Any<CancellationToken>()).Returns(
        [
            GeoGuessrUser.Create("b", "zoe", 2),
            GeoGuessrUser.Create("a", "AnnGeo", 1),
        ]);

        var linked = await new ReadLinkedAccountsHandler(_users, _membership)
            .Handle(new ReadLinkedAccountsQuery(), CancellationToken.None);

        linked.Should().Equal(
            new LinkedAccounts(1, "Ann", "a", "AnnGeo"),
            new LinkedAccounts(2, null, "b", "zoe"));
    }
}
