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
using UseCases.UseCases.Users;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.GeoGuessrAccountLinking;

public sealed class CompleteAccountLinkingHandlerTests
{
    private const ulong DiscordUserId = 555UL;
    private const string GeoGuessrUserId = "ggUser-1";
    private const string Otp = "abcdefghij";
    private const ulong HasLinkedRoleId = 9999UL;
    private const ulong AdminChannelId = 77UL;
    private const ulong StoredMessageId = 4242UL;
    private const ulong ButtonMessageId = 1313UL;

    private readonly IAccountLinkingRequestRepository _requests = Substitute.For<IAccountLinkingRequestRepository>();
    private readonly IGeoGuessrUserRepository _users = Substitute.For<IGeoGuessrUserRepository>();
    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly IDiscordServerRolesAccess _roles = Substitute.For<IDiscordServerRolesAccess>();
    private readonly IDiscordGuildMembershipAccess _membership = Substitute.For<IDiscordGuildMembershipAccess>();
    private readonly IDiscordMessageAccess _messages = Substitute.For<IDiscordMessageAccess>();
    private readonly IDiscordDirectMessageAccess _directMessages = Substitute.For<IDiscordDirectMessageAccess>();
    private readonly ILogger<CompleteAccountLinkingHandler> _logger = Substitute.For<ILogger<CompleteAccountLinkingHandler>>();

    public CompleteAccountLinkingHandlerTests()
    {
        _membership.IsMemberAsync(DiscordUserId, Arg.Any<CancellationToken>()).Returns(true);
        _directMessages
            .SendDirectMessageAsync(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());
    }

    private CompleteAccountLinkingHandler CreateHandler()
    {
        var accountLinkingConfig = Options.Create(new GeoGuessrAccountLinkingConfiguration
        {
            AdminChannelId = AdminChannelId,
            HasLinkedRoleId = HasLinkedRoleId
        });
        return new CompleteAccountLinkingHandler(
            _requests, _users, _mediator, _roles, _membership, _messages, _directMessages, accountLinkingConfig, _logger);
    }

    [Fact]
    public async Task Handle_ReturnsValidationFailure_WhenOtpDoesNotMatch()
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns(request);

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, "WRONG_OTP_"),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.otp_mismatch");
        result.Error.Type.Should().Be(ErrorType.Validation);
        await _roles.DidNotReceive().AddRoleToMembersByUserIdsAsync(
            Arg.Any<IEnumerable<ulong>>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_LinksDiscordIdAndAssignsRole_OnSuccess()
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns(request);

        var trackedUser = GeoGuessrUser.Create(GeoGuessrUserId, "Player1");
        _mediator
            .Send(Arg.Is<ReadOrSyncGeoGuessrUserByUserIdQuery>(q => q!.UserId == GeoGuessrUserId),
                Arg.Any<CancellationToken>())
            .Returns(Result<GeoGuessrUser>.Success(trackedUser));
        _users.ReadForUpdateByUserIdAsync(GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns(trackedUser);

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.User.Should().BeSameAs(trackedUser);
        result.Value.MemberTold.Should().Be(MemberDmOutcome.Delivered);
        await _directMessages.Received(1).SendDirectMessageAsync(
            DiscordUserId, Arg.Is<string>(m => m!.Contains("\"Player1\" was successfully linked")), Arg.Any<CancellationToken>());
        trackedUser.DiscordUserId.Should().Be(DiscordUserId);
        _requests.Received(1).DeleteRequest(request);
        await _roles.Received(1).AddRoleToMembersByUserIdsAsync(
            Arg.Is<IEnumerable<ulong>>(ids => ids!.Single() == DiscordUserId),
            HasLinkedRoleId,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ReturnsRequestNotFound_WhenNoLinkingRequestExists()
    {
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns((GeoGuessrAccountLinkingRequest?)null);

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.request_not_found");
        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    [Fact]
    public async Task Handle_ReturnsUserSyncFailed_WhenUserSyncFails()
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns(request);
        _mediator
            .Send(Arg.Is<ReadOrSyncGeoGuessrUserByUserIdQuery>(q => q!.UserId == GeoGuessrUserId),
                Arg.Any<CancellationToken>())
            .Returns(Result<GeoGuessrUser>.Failure(Error.NotFound("user.not_found", "missing")));

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.user_sync_failed");
    }

    [Theory]
    [InlineData(Otp)]
    [InlineData("WRONG_OTP_")]
    public async Task Handle_RejectsAndEndsTheRequest_WhenTheMemberLeftTheServer(string typedOtp)
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>())
            .Returns(request);
        _membership.IsMemberAsync(DiscordUserId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, typedOtp, ButtonMessageId),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("account_linking.member_left");
        result.Error.Type.Should().Be(ErrorType.Conflict);
        result.Error.Message.Should().Contain($"<@{DiscordUserId}>").And.Contain("no longer on this server");
        await _mediator.Received(1).Send(
            Arg.Is<EndAccountLinkingForDepartedMemberCommand>(c => c!.DiscordUserId == DiscordUserId && c.KnownAdminMessageId == ButtonMessageId),
            Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<ReadOrSyncGeoGuessrUserByUserIdQuery>(), Arg.Any<CancellationToken>());
        await _users.DidNotReceive().ReadForUpdateByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _roles.DidNotReceive().AddRoleToMembersByUserIdsAsync(
            Arg.Any<IEnumerable<ulong>>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    // ---- The admin message (#542) ------------------------------------------------

    private GeoGuessrAccountLinkingRequest ArrangeSuccessfulLink(ulong? storedMessageId)
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        if (storedMessageId is { } id)
        {
            request.RecordAdminMessage(id);
        }

        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(request);
        var trackedUser = GeoGuessrUser.Create(GeoGuessrUserId, "Player1");
        _mediator
            .Send(Arg.Any<ReadOrSyncGeoGuessrUserByUserIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GeoGuessrUser>.Success(trackedUser));
        _users.ReadForUpdateByUserIdAsync(GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(trackedUser);
        return request;
    }

    [Fact]
    public async Task Handle_DeletesTheStoredAdminMessage_OnSuccess()
    {
        ArrangeSuccessfulLink(StoredMessageId);

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp, ButtonMessageId),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _messages.Received(1).DeleteMessageAsync(StoredMessageId, AdminChannelId, Arg.Any<CancellationToken>());
        await _messages.DidNotReceive().DeleteMessageAsync(ButtonMessageId, Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_DeletesTheMessageTheCallerKnows_WhenNoneWasStored()
    {
        ArrangeSuccessfulLink(storedMessageId: null);

        await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp, ButtonMessageId),
            CancellationToken.None);

        await _messages.Received(1).DeleteMessageAsync(ButtonMessageId, AdminChannelId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StillLinks_WhenTheAdminMessageCannotBeDeleted()
    {
        ArrangeSuccessfulLink(StoredMessageId);
        _messages.DeleteMessageAsync(StoredMessageId, AdminChannelId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("already deleted"));

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_KeepsTheAdminMessage_WhenThePasswordIsWrong()
    {
        ArrangeSuccessfulLink(StoredMessageId);

        await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, "WRONG_OTP_", ButtonMessageId),
            CancellationToken.None);

        await _messages.DidNotReceiveWithAnyArgs().DeleteMessageAsync(default, default);
    }

    // ---- Completion DM (#545) -------------------------------------------------

    public static TheoryData<Error, MemberDmOutcome> DmFailures => new()
    {
        { Error.Forbidden(DiscordDmErrorCodes.Disabled, "closed"), MemberDmOutcome.DmsClosed },
        { Error.NotFound(DiscordDmErrorCodes.NoMutualGuild, "gone"), MemberDmOutcome.LeftServer },
        { Error.Unexpected("discord.dm.failed", "boom"), MemberDmOutcome.Failed },
    };

    [Theory]
    [MemberData(nameof(DmFailures))]
    public async Task Handle_StillLinks_AndSaysWhyTheMemberWasNotTold_WhenTheDmFails(Error dmError, MemberDmOutcome expected)
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(request);
        var trackedUser = GeoGuessrUser.Create(GeoGuessrUserId, "Player1");
        _mediator
            .Send(Arg.Any<ReadOrSyncGeoGuessrUserByUserIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GeoGuessrUser>.Success(trackedUser));
        _users.ReadForUpdateByUserIdAsync(GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(trackedUser);
        _directMessages
            .SendDirectMessageAsync(DiscordUserId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(dmError));

        var result = await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, Otp), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.MemberTold.Should().Be(expected);
        trackedUser.DiscordUserId.Should().Be(DiscordUserId);
        _requests.Received(1).DeleteRequest(request);
    }

    [Fact]
    public async Task Handle_SendsNoDm_WhenTheLinkFails()
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, Otp);
        _requests.ReadRequestAsync(DiscordUserId, GeoGuessrUserId, Arg.Any<CancellationToken>()).Returns(request);

        await CreateHandler().Handle(
            new CompleteAccountLinkingCommand(DiscordUserId, GeoGuessrUserId, "WRONG_OTP_"), CancellationToken.None);

        await _directMessages.DidNotReceiveWithAnyArgs().SendDirectMessageAsync(default, default!);
    }
}
