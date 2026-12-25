using Configuration;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class AccountLinkingMemberRepliesTests
{
    private const string Id = "62c353a29d0d57e7b9a3383f";

    private static readonly AccountLinkingAdmin Ann = new() { Name = "Ann_1", GeoGuessrUserId = new string('a', 24) };
    private static readonly AccountLinkingAdmin Ben = new() { Name = "Ben", GeoGuessrUserId = new string('b', 24) };
    private static readonly AccountLinkingAdmin Cy = new() { Name = "Cy", GeoGuessrUserId = new string('c', 24) };

    [Fact]
    public Task NextSteps_NameTheAdminsToMessage() =>
        Verify(AccountLinkingMemberReplies.NextSteps(Id, "Secret123", [Ann, Ben, Cy], alreadyStarted: false));

    [Fact]
    public Task NextSteps_ShowThePasswordAgain_WhenAlreadyStarted() =>
        Verify(AccountLinkingMemberReplies.NextSteps(Id, "Secret123", [], alreadyStarted: true));

    [Fact]
    public void NextSteps_WithOneAdmin_NameOnlyThem() =>
        AccountLinkingMemberReplies.NextSteps(Id, "Secret123", [Ben], alreadyStarted: false)
            .Should().Contain($"direct message to [Ben](<https://www.geoguessr.com/user/{Ben.GeoGuessrUserId}>).");

    [Fact]
    public void LinkedToSomeoneElse_NamesThem_AlsoWhenTheyAreNotInTheServerCache()
    {
        AccountLinkingMemberReplies.LinkedToSomeoneElse(42, "Ann*").Should().Contain(@"linked to **Ann\***.");
        AccountLinkingMemberReplies.LinkedToSomeoneElse(42, null).Should().Contain("linked to <@42>.");
    }
}
