using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Users;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class FriendlyMessageTests
{
    [Fact]
    public void A_refusal_says_its_real_reason()
    {
        const string reason = "Only admins can read another member's quiz stats.";

        ClubBotInteractionModule.FriendlyMessageFor(Error.Forbidden("x.y", reason)).Should().Be(reason);
        ClubBotInteractionModule.FriendlyMessageFor(Error.Unauthorized("x.y", reason)).Should().Be(reason);
    }

    [Fact]
    public void A_refusal_without_a_reason_stays_general()
    {
        ClubBotInteractionModule.FriendlyMessageFor(Error.Forbidden("x.y", "")).Should().Be("You do not have permission to do that.");
        ClubBotInteractionModule.FriendlyMessageFor(Error.Unauthorized("x.y", "")).Should().Be("You must be authenticated to do that.");
    }

    [Fact]
    public void An_unexpected_error_never_shows_its_message() =>
        ClubBotInteractionModule.FriendlyMessageFor(Error.Unexpected("x.y", "Npgsql: connection refused"))
            .Should().NotContain("Npgsql");

    [Theory]
    [InlineData(true, "You have not linked your GeoGuessr account yet. You can link it with `/gg-account link`.")]
    [InlineData(false, "**Ada** has not linked their GeoGuessr account yet. They can link it with `/gg-account link`.")]
    public void User_info_says_how_to_link(bool isCaller, string expected)
    {
        var notLinked = Error.NotFound("account_linking.not_linked", "No linked account.");

        UserInfoModule.NotLinkedMessage("Ada", isCaller).Should().Be(expected);
        UserInfoModule.ProfileFailureMessage(notLinked, "Ada", isCaller).Should().Be(expected);
    }

    [Fact]
    public void User_info_does_not_call_a_linked_member_unlinked_when_the_profile_cannot_be_read() =>
        UserInfoModule.ProfileFailureMessage(Error.NotFound(AccountLinkingQueriesHandler.ProfileNotFoundCode, "x"), "Ada", isCaller: false)
            .Should().Be("The GeoGuessr profile could not be read. Please try again later.");
}
