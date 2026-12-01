using Configuration;
using Entities;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.GeoGuessrAccountLinking;

/// <summary>Stale linking requests expire (#546).</summary>
public sealed class ExpireAccountLinkingRequestHandlerTests
{
    private const ulong DiscordUserId = 555UL;
    private const string GeoGuessrUserId = "ggUser-000000000000001";
    private const ulong AdminChannelId = 4242UL;
    private const ulong AdminMessageId = 9191UL;

    private static readonly DateTimeOffset Now = new(2026, 12, 1, 4, 0, 0, TimeSpan.Zero);

    private readonly IAccountLinkingRequestRepository _requests = Substitute.For<IAccountLinkingRequestRepository>();
    private readonly IDiscordMessageAccess _messages = Substitute.For<IDiscordMessageAccess>();
    private readonly IDiscordDirectMessageAccess _directMessages = Substitute.For<IDiscordDirectMessageAccess>();
    private readonly ISender _mediator = Substitute.For<ISender>();

    private readonly GeoGuessrAccountLinkingConfiguration _options = new()
    {
        AdminChannelId = AdminChannelId,
        HasLinkedRoleId = 1UL,
        RequestLifetimeDays = 7,
    };

    public ExpireAccountLinkingRequestHandlerTests()
    {
        _directMessages
            .SendDirectMessageAsync(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
    }

    private ExpireAccountLinkingRequestHandler CreateHandler() => new(
        _requests, _messages, _directMessages, new FakeTimeProvider(Now), Options.Create(_options),
        NullLogger<ExpireAccountLinkingRequestHandler>.Instance);

    private ExpireStaleAccountLinkingRequestsHandler CreateSweep() => new(
        _requests, _mediator, new FakeTimeProvider(Now), Options.Create(_options),
        NullLogger<ExpireStaleAccountLinkingRequestsHandler>.Instance);

    private GeoGuessrAccountLinkingRequest PendingRequest(TimeSpan age, ulong? adminMessageId = AdminMessageId)
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, "pw", Now - age);
        if (adminMessageId is { } id)
        {
            request.RecordAdminMessage(id);
        }

        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(request);
        return request;
    }

    private static ExpireAccountLinkingRequestCommand Command => new(DiscordUserId, GeoGuessrUserId);

    [Fact]
    public async Task Expire_DeletesTheRequestAndItsAdminMessage_AndTellsMemberAndAdmins()
    {
        var request = PendingRequest(TimeSpan.FromDays(7));

        var result = await CreateHandler().Handle(Command, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(MemberDmOutcome.Delivered);
        _requests.Received(1).DeleteRequest(request);
        await _messages.Received(1).DeleteMessageAsync(AdminMessageId, AdminChannelId, Arg.Any<CancellationToken>());
        await _directMessages.Received(1).SendDirectMessageAsync(
            DiscordUserId,
            "Your GeoGuessr account linking request expired because it wasn't completed within 7 days. " +
            "You can start a new one with `/gg-account link`.",
            Arg.Any<CancellationToken>());
        await _messages.Received(1).SendMessageAsync(
            Arg.Is<string>(m => m.Contains($"<@{DiscordUserId}>") && m.Contains(GeoGuessrUserId) &&
                                m.Contains("within 7 days") && m.EndsWith("They were told by DM.")),
            AdminChannelId,
            MessageMentions.None,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Expire_LeavesAYoungerRequestAlone()
    {
        var request = PendingRequest(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));

        var result = await CreateHandler().Handle(Command, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.request_not_expired");
        _requests.DidNotReceive().DeleteRequest(request);
        await _directMessages.DidNotReceiveWithAnyArgs().SendDirectMessageAsync(default, default!, default);
    }

    [Fact]
    public async Task Expire_FailsQuietly_WhenTheRequestEndedSinceTheSweepReadIt()
    {
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns((GeoGuessrAccountLinkingRequest?)null);

        var result = await CreateHandler().Handle(Command, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        await _messages.DidNotReceiveWithAnyArgs()
            .SendMessageAsync(default!, default, default(MessageMentions)!, default);
    }

    [Theory]
    [InlineData(DiscordDmErrorCodes.Disabled, MemberDmOutcome.DmsClosed, "don't accept direct messages")]
    [InlineData(DiscordDmErrorCodes.NoMutualGuild, MemberDmOutcome.LeftServer, "no longer on the server")]
    [InlineData("discord.dm.failed", MemberDmOutcome.Failed, "see the logs")]
    public async Task Expire_TellsTheAdmins_WhenTheMemberCouldNotBeTold(
        string errorCode, MemberDmOutcome expected, string note)
    {
        var request = PendingRequest(TimeSpan.FromDays(10));
        _directMessages
            .SendDirectMessageAsync(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.Unexpected(errorCode, "nope")));

        var result = await CreateHandler().Handle(Command, CancellationToken.None);

        result.Value.Should().Be(expected);
        _requests.Received(1).DeleteRequest(request);
        await _messages.Received(1).SendMessageAsync(
            Arg.Is<string>(m => m.Contains(note)), AdminChannelId, MessageMentions.None, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Expire_StillExpires_WhenTheAdminNoticeFails()
    {
        PendingRequest(TimeSpan.FromDays(8), adminMessageId: null);
        _messages
            .SendMessageAsync(Arg.Any<string>(), Arg.Any<ulong>(), Arg.Any<MessageMentions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Discord is down"));

        var result = await CreateHandler().Handle(Command, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _messages.DidNotReceiveWithAnyArgs().DeleteMessageAsync(default, default, default);
    }

    [Fact]
    public void ExpiredMessage_SaysOneDay_InTheSingular()
    {
        ExpireAccountLinkingRequestHandler.ExpiredMessage(1).Should().Contain("within 1 day.");
    }

    [Fact]
    public async Task Sweep_ExpiresEveryRequestOlderThanTheLifetime_OneCommandEach()
    {
        var first = GeoGuessrAccountLinkingRequest.Create(1UL, "gg-1", "pw", Now.AddDays(-9));
        var second = GeoGuessrAccountLinkingRequest.Create(2UL, "gg-2", "pw", Now.AddDays(-8));
        _requests.ReadRequestsCreatedBeforeAsync(Now.AddDays(-7), Arg.Any<CancellationToken>())
            .Returns([first, second]);
        _mediator.Send(Arg.Is<ExpireAccountLinkingRequestCommand>(c => c.DiscordUserId == 1UL), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        _mediator.Send(Arg.Is<ExpireAccountLinkingRequestCommand>(c => c.DiscordUserId == 2UL), Arg.Any<CancellationToken>())
            .Returns(Result<MemberDmOutcome>.Success(MemberDmOutcome.Delivered));

        var expired = await CreateSweep().Handle(new ExpireStaleAccountLinkingRequestsCommand(), CancellationToken.None);

        expired.Should().Be(1, "one failure must not keep the other request from expiring");
        await _mediator.Received(1).Send(new ExpireAccountLinkingRequestCommand(2UL, "gg-2"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sweep_DoesNothing_WhenSwitchedOff()
    {
        _options.ExpireStaleRequests = false;

        var expired = await CreateSweep().Handle(new ExpireStaleAccountLinkingRequestsCommand(), CancellationToken.None);

        expired.Should().Be(0);
        await _requests.DidNotReceiveWithAnyArgs().ReadRequestsCreatedBeforeAsync(default, default);
    }
}
