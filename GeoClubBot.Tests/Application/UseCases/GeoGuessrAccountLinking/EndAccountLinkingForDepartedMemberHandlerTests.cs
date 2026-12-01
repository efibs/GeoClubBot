using Configuration;
using Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.GeoGuessrAccountLinking;

public sealed class EndAccountLinkingForDepartedMemberHandlerTests
{
    private const ulong DiscordUserId = 555UL;
    private const string GeoGuessrUserId = "ggUser-1";
    private const ulong AdminChannelId = 77UL;
    private const ulong AdminMessageId = 4242UL;

    private readonly IAccountLinkingRequestRepository _requests = Substitute.For<IAccountLinkingRequestRepository>();
    private readonly IGeoGuessrUserRepository _users = Substitute.For<IGeoGuessrUserRepository>();
    private readonly IDiscordMessageAccess _messages = Substitute.For<IDiscordMessageAccess>();

    private EndAccountLinkingForDepartedMemberHandler CreateHandler() => new(
        _requests,
        _users,
        _messages,
        Options.Create(new GeoGuessrAccountLinkingConfiguration { AdminChannelId = AdminChannelId, HasLinkedRoleId = 1UL }),
        Substitute.For<ILogger<EndAccountLinkingForDepartedMemberHandler>>());

    private GeoGuessrAccountLinkingRequest PendingRequest(ulong? adminMessageId)
    {
        var request = GeoGuessrAccountLinkingRequest.Create(DiscordUserId, GeoGuessrUserId, "abcdefghij");
        if (adminMessageId is { } id)
        {
            request.RecordAdminMessage(id);
        }

        _requests.ReadRequestAsync(DiscordUserId, Arg.Any<CancellationToken>()).Returns(request);
        return request;
    }

    [Fact]
    public async Task Handle_DeletesThePendingRequestAndItsAdminMessage()
    {
        var request = PendingRequest(AdminMessageId);

        var result = await CreateHandler().Handle(new EndAccountLinkingForDepartedMemberCommand(DiscordUserId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _requests.Received(1).DeleteRequest(request);
        await _messages.Received(1).DeleteMessageAsync(AdminMessageId, AdminChannelId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StillDeletesTheRequest_WhenNoAdminMessageWasRecorded()
    {
        var request = PendingRequest(adminMessageId: null);

        var result = await CreateHandler().Handle(new EndAccountLinkingForDepartedMemberCommand(DiscordUserId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _requests.Received(1).DeleteRequest(request);
        await _messages.DidNotReceiveWithAnyArgs().DeleteMessageAsync(default, default);
    }

    [Fact]
    public async Task Handle_StillDeletesTheRequest_WhenTheAdminMessageCannotBeDeleted()
    {
        var request = PendingRequest(AdminMessageId);
        _messages.DeleteMessageAsync(AdminMessageId, AdminChannelId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("already deleted"));

        var result = await CreateHandler().Handle(new EndAccountLinkingForDepartedMemberCommand(DiscordUserId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _requests.Received(1).DeleteRequest(request);
    }

    [Fact]
    public async Task Handle_UnlinksALinkedMember()
    {
        var user = GeoGuessrUser.Create(GeoGuessrUserId, "Player1", DiscordUserId);
        _users.ReadForUpdateByDiscordUserIdAsync(DiscordUserId, Arg.Any<CancellationToken>()).Returns(user);

        var result = await CreateHandler().Handle(new EndAccountLinkingForDepartedMemberCommand(DiscordUserId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        user.DiscordUserId.Should().BeNull();
        _requests.DidNotReceiveWithAnyArgs().DeleteRequest(default!);
    }

    [Fact]
    public async Task Handle_DeletesTheMessageTheCallerKnows_WhenNoneWasRecorded()
    {
        PendingRequest(adminMessageId: null);

        await CreateHandler().Handle(
            new EndAccountLinkingForDepartedMemberCommand(DiscordUserId, KnownAdminMessageId: 1313UL),
            CancellationToken.None);

        await _messages.Received(1).DeleteMessageAsync(1313UL, AdminChannelId, Arg.Any<CancellationToken>());
    }
}
