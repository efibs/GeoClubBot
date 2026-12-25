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

    private const string Id = "62c353a29d0d57e7b9a3383f";

    [Fact]
    public void RequestStarted_ShowsBothNames_AndLinksTheProfile() =>
        AccountLinkingAdminReplies.RequestStarted(42, "Ann_1", Id, "AnnGeo").Should().StartWith(
            $@"**Ann\_1** (<@42>) started the linking process for the GeoGuessr account [AnnGeo](<https://www.geoguessr.com/user/{Id}>).");

    [Fact]
    public void RequestStarted_ShowsTheId_WhenTheNicknameIsUnknown() =>
        AccountLinkingAdminReplies.RequestStarted(42, "Ann", Id, null)
            .Should().Contain($"[{Id}](<https://www.geoguessr.com/user/{Id}>)");

    [Fact]
    public void RequestStarted_KeepsANicknameFromPuttingItsOwnLinkTarget() =>
        AccountLinkingAdminReplies.RequestStarted(42, "Ann", Id, "Ann](<x>)[y")
            .Should().Contain(@"[Ann\](").And.Contain($@"\[y](<https://www.geoguessr.com/user/{Id}>)");

    [Fact]
    public void Replies_NameTheMember_AndTheAccount()
    {
        AccountLinkingAdminReplies.NoOpenRequest("Ann").Should().Be("**Ann** has no open linking request.");
        AccountLinkingAdminReplies.NotLinked("Ann").Should().Be("**Ann** is not linked to a GeoGuessr account.");
        AccountLinkingAdminReplies.Unlinked("Ann", Id, "AnnGeo").Should().Be(
            $"**Ann** is no longer linked to the GeoGuessr account [AnnGeo](<https://www.geoguessr.com/user/{Id}>).");
    }
}
