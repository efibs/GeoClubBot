using Configuration;
using Constants;
using Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging;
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

public sealed class StartAndCancelAccountLinkingHandlerTests
{
    private const ulong DiscordUserId = 555UL;
    private const string GeoGuessrUserId = "ggUser-000000000000001";

    private readonly IAccountLinkingRequestRepository _requests = Substitute.For<IAccountLinkingRequestRepository>();

    [Fact]
    public async Task Start_CreatesRequest_AndReturnsOneTimePassword()
    {
        _requests.ReadRequestAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns((GeoGuessrAccountLinkingRequest?)null);

        var result = await new StartAccountLinkingHandler(_requests, TimeProvider.System)
            .Handle(new StartAccountLinkingCommand(DiscordUserId, GeoGuessrUserId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().HaveLength(StringLengthConstants.AccountLinkingRequestOneTimePasswordLength);
        _requests.Received(1).AddRequest(Arg.Is<GeoGuessrAccountLinkingRequest>(r =>
            r!.DiscordUserId == DiscordUserId &&
            r.GeoGuessrUserId == GeoGuessrUserId &&
            r.OneTimePassword == result.Value));
    }

    [Fact]
    public async Task Start_StampsTheRequest_WithWhenItWasStarted()
    {
        var now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        _requests.ReadRequestAsync(DiscordUserId, Arg.Any<CancellationToken>())
            .Returns((GeoGuessrAccountLinkingRequest?)null);

        await new StartAccountLinkingHandler(_requests, new FakeTimeProvider(now))
            .Handle(new StartAccountLinkingCommand(DiscordUserId, GeoGuessrUserId), CancellationToken.None);

        _requests.Received(1).AddRequest(Arg.Is<GeoGuessrAccountLinkingRequest>(r => r!.CreatedAt == now));
    }

    [Fact]
    public async Task Start_ReturnsConflict_WhenRequestAlreadyExists()
    {
        var existing = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, "pw");
        _requests.ReadRequestAsync(DiscordUserId, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await new StartAccountLinkingHandler(_requests, TimeProvider.System)
            .Handle(new StartAccountLinkingCommand(DiscordUserId, GeoGuessrUserId), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.in_progress");
        result.Error.Type.Should().Be(ErrorType.Conflict);
        _requests.DidNotReceive().AddRequest(Arg.Any<GeoGuessrAccountLinkingRequest>());
    }

    // ---- Cancel (#542) --------------------------------------------------------

    private const ulong AdminChannelId = 77UL;
    private const ulong StoredMessageId = 4242UL;
    private const ulong ButtonMessageId = 1313UL;

    private readonly IDiscordMessageAccess _messages = Substitute.For<IDiscordMessageAccess>();
    private readonly IDiscordDirectMessageAccess _directMessages = Substitute.For<IDiscordDirectMessageAccess>();

    private CancelAccountLinkingHandler CreateCancelHandler()
    {
        _directMessages
            .SendDirectMessageAsync(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
        return new CancelAccountLinkingHandler(
            _requests,
            _messages,
            _directMessages,
            Options.Create(new GeoGuessrAccountLinkingConfiguration { AdminChannelId = AdminChannelId, HasLinkedRoleId = 1UL }),
            Substitute.For<ILogger<CancelAccountLinkingHandler>>());
    }

    private GeoGuessrAccountLinkingRequest PendingRequest(ulong? adminMessageId)
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, "pw");
        if (adminMessageId is { } id)
        {
            request.RecordAdminMessage(id);
        }

        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(request);
        return request;
    }

    [Theory]
    [InlineData(AccountLinkingCanceledBy.Admin)]
    [InlineData(AccountLinkingCanceledBy.Member)]
    public async Task Cancel_DeletesTheRequestAndItsAdminMessage(AccountLinkingCanceledBy canceledBy)
    {
        var request = PendingRequest(StoredMessageId);

        var result = await CreateCancelHandler()
            .Handle(new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, canceledBy), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _requests.Received(1).DeleteRequest(request);
        await _messages.Received(1).DeleteMessageAsync(StoredMessageId, AdminChannelId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cancel_PrefersTheStoredMessage_OverTheOneTheCallerKnows()
    {
        PendingRequest(StoredMessageId);

        await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin, ButtonMessageId),
            CancellationToken.None);

        await _messages.Received(1).DeleteMessageAsync(StoredMessageId, AdminChannelId, Arg.Any<CancellationToken>());
        await _messages.DidNotReceive().DeleteMessageAsync(ButtonMessageId, Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cancel_DeletesTheMessageTheCallerKnows_WhenNoneWasStored()
    {
        PendingRequest(adminMessageId: null);

        await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin, ButtonMessageId),
            CancellationToken.None);

        await _messages.Received(1).DeleteMessageAsync(ButtonMessageId, AdminChannelId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cancel_DeletesNoMessage_WhenNoneIsKnown()
    {
        var request = PendingRequest(adminMessageId: null);

        var result = await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _requests.Received(1).DeleteRequest(request);
        await _messages.DidNotReceiveWithAnyArgs().DeleteMessageAsync(default, default);
    }

    [Fact]
    public async Task Cancel_StillSucceeds_WhenTheMessageCannotBeDeleted()
    {
        var request = PendingRequest(StoredMessageId);
        _messages.DeleteMessageAsync(StoredMessageId, AdminChannelId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("already deleted"));

        var result = await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _requests.Received(1).DeleteRequest(request);
    }

    [Fact]
    public async Task Cancel_ByAnAdmin_TellsTheMemberByDm()
    {
        PendingRequest(StoredMessageId);

        await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin),
            CancellationToken.None);

        await _directMessages.Received(1).SendDirectMessageAsync(
            DiscordUserId,
            Arg.Is<string>(m => m!.Contains("canceled by an admin") && m.Contains("/gg-account link")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cancel_ByTheMember_SendsNoDm()
    {
        PendingRequest(StoredMessageId);

        await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Member),
            CancellationToken.None);

        await _directMessages.DidNotReceiveWithAnyArgs().SendDirectMessageAsync(default, default!);
    }

    [Fact]
    public async Task Cancel_StillSucceeds_WhenTheDmFails()
    {
        var request = PendingRequest(StoredMessageId);
        var handler = CreateCancelHandler();
        _directMessages
            .SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.Forbidden("discord.dm.disabled", "DMs disabled")));

        var result = await handler.Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(MemberDmOutcome.DmsClosed);
        _requests.Received(1).DeleteRequest(request);
    }

    [Theory]
    [InlineData(AccountLinkingCanceledBy.Admin, MemberDmOutcome.Delivered)]
    [InlineData(AccountLinkingCanceledBy.Member, MemberDmOutcome.NotSent)]
    public async Task Cancel_SaysWhetherTheMemberWasTold(AccountLinkingCanceledBy canceledBy, MemberDmOutcome expected)
    {
        PendingRequest(StoredMessageId);

        var result = await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, canceledBy), CancellationToken.None);

        result.Value.Should().Be(expected);
    }

    [Fact]
    public async Task Cancel_ReportsLeftServer_WhenTheMemberSharesNoServerWithTheBot()
    {
        PendingRequest(StoredMessageId);
        var handler = CreateCancelHandler();
        _directMessages
            .SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.NotFound(DiscordDmErrorCodes.NoMutualGuild, "gone")));

        var result = await handler.Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(MemberDmOutcome.LeftServer);
    }

    [Fact]
    public async Task Cancel_ReturnsNotFound_AndTouchesNothing_WhenNoRequest()
    {
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns((GeoGuessrAccountLinkingRequest?)null);

        var result = await CreateCancelHandler().Handle(
            new CancelAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, AccountLinkingCanceledBy.Admin, ButtonMessageId),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.request_not_found");
        _requests.DidNotReceive().DeleteRequest(Arg.Any<GeoGuessrAccountLinkingRequest>());
        await _messages.DidNotReceiveWithAnyArgs().DeleteMessageAsync(default, default);
        await _directMessages.DidNotReceiveWithAnyArgs().SendDirectMessageAsync(default, default!);
    }
}
