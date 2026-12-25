using Discord;
using FluentAssertions;
using GeoClubBot.Discord.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// Discord turns the first follow-up after a public deferral into the public placeholder's text (#638), so
/// that placeholder, and nothing else, has to go before an error is sent.
/// </summary>
public sealed class PrivateErrorReplyTests
{
    private const string Message = "Unknown club.";

    private readonly IDiscordInteraction _interaction = Substitute.For<IDiscordInteraction>();

    [Fact]
    public async Task RespondsPrivately_WhenNothingWasSentYet()
    {
        _interaction.HasResponded.Returns(false);

        await SendAsync();

        await _interaction.Received(1).RespondAsync(Message, ephemeral: true, allowedMentions: AllowedMentions.None);
        await _interaction.DidNotReceive().GetOriginalResponseAsync(Arg.Any<RequestOptions>());
        await _interaction.DidNotReceive().DeleteOriginalResponseAsync(Arg.Any<RequestOptions>());
    }

    [Fact]
    public async Task DeletesThePublicPlaceholder_BeforeTheFollowUp()
    {
        HasOriginalResponse(MessageFlags.Loading);

        await SendAsync();

        Received.InOrder(() =>
        {
            _interaction.DeleteOriginalResponseAsync(Arg.Any<RequestOptions>());
            _interaction.FollowupAsync(Message, ephemeral: true, allowedMentions: AllowedMentions.None);
        });
    }

    /// <summary>
    /// A result already posted, the message a clicked button is on (neither is loading), and a placeholder only
    /// the member sees anyway.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(MessageFlags.None)]
    [InlineData(MessageFlags.SuppressEmbeds)]
    [InlineData(MessageFlags.Ephemeral)]
    [InlineData(MessageFlags.Loading | MessageFlags.Ephemeral)]
    public async Task KeepsAnyOtherOriginalResponse(MessageFlags? flags)
    {
        HasOriginalResponse(flags);

        await SendAsync();

        await _interaction.DidNotReceive().DeleteOriginalResponseAsync(Arg.Any<RequestOptions>());
        await ReceivedThePrivateFollowUpAsync();
    }

    [Fact]
    public async Task StillReplies_WhenThereIsNoOriginalResponse()
    {
        _interaction.HasResponded.Returns(true);
        _interaction.GetOriginalResponseAsync(Arg.Any<RequestOptions>()).Returns((IUserMessage)null!);

        await SendAsync();

        await _interaction.DidNotReceive().DeleteOriginalResponseAsync(Arg.Any<RequestOptions>());
        await ReceivedThePrivateFollowUpAsync();
    }

    [Fact]
    public async Task StillReplies_WhenThePlaceholderCannotBeDeleted()
    {
        HasOriginalResponse(MessageFlags.Loading);
        _interaction.DeleteOriginalResponseAsync(Arg.Any<RequestOptions>()).ThrowsAsync(new TimeoutException());

        await SendAsync();

        await ReceivedThePrivateFollowUpAsync();
    }

    [Fact]
    public async Task StillReplies_WhenTheOriginalResponseCannotBeRead()
    {
        _interaction.HasResponded.Returns(true);
        _interaction.GetOriginalResponseAsync(Arg.Any<RequestOptions>()).ThrowsAsync(new TimeoutException());

        await SendAsync();

        await _interaction.DidNotReceive().DeleteOriginalResponseAsync(Arg.Any<RequestOptions>());
        await ReceivedThePrivateFollowUpAsync();
    }

    [Fact]
    public async Task LetsTheCallerKnow_WhenTheReplyItselfFails()
    {
        HasOriginalResponse(MessageFlags.None);
        _interaction.FollowupAsync(Message, ephemeral: true, allowedMentions: AllowedMentions.None)
            .ThrowsAsync(new TimeoutException());

        await FluentActions.Awaiting(SendAsync).Should().ThrowAsync<TimeoutException>();
    }

    private Task SendAsync() => PrivateErrorReply.SendAsync(_interaction, Message, NullLogger.Instance);

    private void HasOriginalResponse(MessageFlags? flags)
    {
        var original = Substitute.For<IUserMessage>();
        original.Flags.Returns(flags);
        _interaction.HasResponded.Returns(true);
        _interaction.GetOriginalResponseAsync(Arg.Any<RequestOptions>()).Returns(original);
    }

    private Task ReceivedThePrivateFollowUpAsync() =>
        _interaction.Received(1).FollowupAsync(Message, ephemeral: true, allowedMentions: AllowedMentions.None);
}
