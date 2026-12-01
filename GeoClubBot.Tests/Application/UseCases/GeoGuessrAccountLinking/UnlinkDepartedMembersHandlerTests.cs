using Configuration;
using Entities;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.GeoGuessrAccountLinking;

public sealed class UnlinkDepartedMembersHandlerTests
{
    private readonly IGeoGuessrUserRepository _users = Substitute.For<IGeoGuessrUserRepository>();
    private readonly IAccountLinkingRequestRepository _requests = Substitute.For<IAccountLinkingRequestRepository>();
    private readonly IDiscordGuildMembershipAccess _membership = Substitute.For<IDiscordGuildMembershipAccess>();
    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly List<GeoGuessrUser> _linked = [];
    private readonly List<GeoGuessrAccountLinkingRequest> _pending = [];

    public UnlinkDepartedMembersHandlerTests()
    {
        _users.ReadAllLinkedUsersAsync(Arg.Any<CancellationToken>()).Returns(_ => _linked.ToList());
        _requests.ReadAllRequestsAsync(Arg.Any<CancellationToken>()).Returns(_ => _pending.ToList());
        _membership.IsMemberAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(true);
        _mediator.Send(Arg.Any<EndAccountLinkingForDepartedMemberCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
    }

    private UnlinkDepartedMembersHandler CreateHandler(int limit = 5) => new(
        _users,
        _requests,
        _membership,
        _mediator,
        Options.Create(new GeoGuessrAccountLinkingConfiguration
        {
            AdminChannelId = 1UL,
            HasLinkedRoleId = 2UL,
            MaxDepartedMembersPerSweep = limit,
        }),
        Substitute.For<ILogger<UnlinkDepartedMembersHandler>>());

    private void Linked(ulong discordUserId, bool onServer)
    {
        _linked.Add(GeoGuessrUser.Create($"gg-{discordUserId}", $"nick-{discordUserId}", discordUserId));
        _membership.IsMemberAsync(discordUserId, Arg.Any<CancellationToken>()).Returns(onServer);
    }

    private void Pending(ulong discordUserId, bool onServer)
    {
        _pending.Add(GeoGuessrAccountLinkingRequest.Create(discordUserId, $"req-{discordUserId}", "abcdefghij"));
        _membership.IsMemberAsync(discordUserId, Arg.Any<CancellationToken>()).Returns(onServer);
    }

    private Task<Result<DepartedMembersSweepReport>> RunAsync(bool dryRun, bool ignoreLimit = false, int limit = 5) =>
        CreateHandler(limit).Handle(new UnlinkDepartedMembersCommand(dryRun, ignoreLimit), CancellationToken.None);

    private Task EndedFor(ulong discordUserId, int times = 1) =>
        _mediator.Received(times).Send(
            Arg.Is<EndAccountLinkingForDepartedMemberCommand>(c => c.DiscordUserId == discordUserId),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task Handle_EndsLinkingOnlyForMembersWhoLeft()
    {
        Linked(1, onServer: true);
        Linked(2, onServer: false);
        Pending(3, onServer: false);
        Pending(4, onServer: true);

        var report = (await RunAsync(dryRun: false)).Value;

        report.CheckedCount.Should().Be(4);
        report.Applied.Should().BeTrue();
        report.Departed.Select(d => d.DiscordUserId).Should().Equal(2UL, 3UL);
        await EndedFor(2);
        await EndedFor(3);
        await EndedFor(1, times: 0);
        await EndedFor(4, times: 0);
    }

    [Fact]
    public async Task Handle_ChecksAMemberWithBothALinkAndARequestOnce()
    {
        Linked(7, onServer: false);
        Pending(7, onServer: false);

        var report = (await RunAsync(dryRun: false)).Value;

        report.CheckedCount.Should().Be(1);
        report.Departed.Should().ContainSingle().Which.Should().Be(
            new DepartedMember(7, "gg-7", "nick-7", "req-7"));
        await _membership.Received(1).IsMemberAsync(7, Arg.Any<CancellationToken>());
        await EndedFor(7);
    }

    [Fact]
    public async Task Handle_DryRun_ReportsButChangesNothing()
    {
        Linked(2, onServer: false);

        var report = (await RunAsync(dryRun: true)).Value;

        report.Departed.Should().ContainSingle();
        report.Applied.Should().BeFalse();
        await _mediator.DidNotReceiveWithAnyArgs().Send(default(EndAccountLinkingForDepartedMemberCommand)!, default);
    }

    [Fact]
    public async Task Handle_MoreGoneThanTheLimit_ChangesNothing()
    {
        Linked(1, onServer: false);
        Linked(2, onServer: false);
        Linked(3, onServer: false);

        var report = (await RunAsync(dryRun: false, limit: 2)).Value;

        report.StoppedByLimit.Should().BeTrue();
        report.Limit.Should().Be(2);
        report.Departed.Should().HaveCount(3);
        report.Applied.Should().BeFalse();
        await _mediator.DidNotReceiveWithAnyArgs().Send(default(EndAccountLinkingForDepartedMemberCommand)!, default);
    }

    [Fact]
    public async Task Handle_ExactlyTheLimitGone_GoesAhead()
    {
        Linked(1, onServer: false);
        Linked(2, onServer: false);

        var report = (await RunAsync(dryRun: false, limit: 2)).Value;

        report.StoppedByLimit.Should().BeFalse();
        await EndedFor(1);
        await EndedFor(2);
    }

    [Fact]
    public async Task Handle_IgnoreLimit_GoesAheadAnyway()
    {
        Linked(1, onServer: false);
        Linked(2, onServer: false);

        var report = (await RunAsync(dryRun: false, ignoreLimit: true, limit: 1)).Value;

        report.StoppedByLimit.Should().BeFalse();
        await EndedFor(1);
        await EndedFor(2);
    }

    [Fact]
    public async Task Handle_MembershipThatCannotBeChecked_IsNeverTreatedAsLeft()
    {
        Linked(1, onServer: false);
        Linked(2, onServer: true);
        _membership.IsMemberAsync(2, Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));

        var report = (await RunAsync(dryRun: false)).Value;

        report.Unverifiable.Should().Equal(2UL);
        report.Departed.Select(d => d.DiscordUserId).Should().Equal(1UL);
        await EndedFor(2, times: 0);
    }

    [Fact]
    public async Task Handle_OneFailure_DoesNotStopTheOthers()
    {
        Linked(1, onServer: false);
        Linked(2, onServer: false);
        Linked(3, onServer: false);
        _mediator.Send(Arg.Is<EndAccountLinkingForDepartedMemberCommand>(c => c.DiscordUserId == 1), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("db down"));
        _mediator.Send(Arg.Is<EndAccountLinkingForDepartedMemberCommand>(c => c.DiscordUserId == 2), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(new Error("x", "rejected", ErrorType.Conflict)));

        var report = (await RunAsync(dryRun: false)).Value;

        report.Failed.Should().Equal(1UL, 2UL);
        await EndedFor(3);
    }

    [Fact]
    public async Task Handle_NobodyLinked_ChecksNothing()
    {
        var report = (await RunAsync(dryRun: false)).Value;

        report.CheckedCount.Should().Be(0);
        report.Departed.Should().BeEmpty();
        await _membership.DidNotReceiveWithAnyArgs().IsMemberAsync(default);
    }
}
