using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class AccountLinkingAdminRepliesTests
{
    [Theory]
    [InlineData(MemberDmOutcome.Delivered)]
    [InlineData(MemberDmOutcome.NotSent)]
    public void For_IsTheBareReply_WhenNothingNeedsSaying(MemberDmOutcome outcome) =>
        AccountLinkingAdminReplies.For(AccountLinkingAdminReplies.Completed, outcome)
            .Should().Be("Account linking was successful.");

    [Theory]
    [InlineData(MemberDmOutcome.DmsClosed, "don't accept direct messages", true)]
    [InlineData(MemberDmOutcome.LeftServer, "no longer on the server", false)]
    [InlineData(MemberDmOutcome.Failed, "failed", true)]
    public void For_AddsWhyTheMemberWasNotTold(MemberDmOutcome outcome, string reason, bool asksTheAdminToTellThem)
    {
        var reply = AccountLinkingAdminReplies.For(AccountLinkingAdminReplies.Canceled, outcome);

        reply.Should().StartWith("Account linking was successfully canceled.\n").And.Contain(reason);
        reply.Contains("let them know yourself").Should().Be(asksTheAdminToTellThem);
    }
}
