using Discord;
using UseCases.UseCases.GeoGuessrAccountLinking;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;

/// <summary>
/// What admins read about linking: the message announcing a request (#640) and the replies when they end one,
/// with a note when the member wasn't told (#545).
/// </summary>
public static class AccountLinkingAdminReplies
{
    public const string Completed = "Account linking was successful.";
    public const string Canceled = "Account linking was successfully canceled.";

    public static string For(string reply, MemberDmOutcome memberTold) =>
        MemberNotToldNote(memberTold) is { } note ? $"{reply}\n{note}" : reply;

    /// <summary>The message announcing a new request in the admins' channel; its buttons carry the ids.</summary>
    /// <param name="nickname"><c>null</c> when it could not be read; the user id is shown instead.</param>
    public static string RequestStarted(
        ulong discordUserId, string displayName, string geoGuessrUserId, string? nickname) =>
        $"**{Format.Sanitize(displayName)}** (<@{discordUserId}>) started the linking process for the GeoGuessr account " +
        $"{Account(geoGuessrUserId, nickname)}. Click the button below to complete the linking process.\n\n" +
        "**Only accept the password if it was sent to you by the correct user inside GeoGuessr!**";

    public static string NoOpenRequest(string displayName) =>
        $"**{Format.Sanitize(displayName)}** has no open linking request.";

    public static string NotLinked(string displayName) =>
        $"**{Format.Sanitize(displayName)}** is not linked to a GeoGuessr account.";

    public static string Unlinked(string displayName, string geoGuessrUserId, string nickname) =>
        $"**{Format.Sanitize(displayName)}** is no longer linked to the GeoGuessr account {Account(geoGuessrUserId, nickname)}.";

    /// <summary>"End", because the question's other button is called Cancel.</summary>
    public static string CancelQuestion(string displayName, string geoGuessrUserId, string? nickname) =>
        $"End the request of **{Format.Sanitize(displayName)}** to link the GeoGuessr account {Account(geoGuessrUserId, nickname)}? " +
        "This can't be undone: their password stops working, and they would have to start again.";

    public static string UnlinkQuestion(string displayName, string geoGuessrUserId, string nickname) =>
        $"Unlink **{Format.Sanitize(displayName)}** from the GeoGuessr account {Account(geoGuessrUserId, nickname)}? " +
        "They lose the roles that come with the link. This can't be undone: to be linked again, they would have to start again.";

    private static string Account(string geoGuessrUserId, string? nickname)
    {
        // Brackets, too: a nickname must not end the link's text and put a target of its own.
        var label = string.IsNullOrWhiteSpace(nickname)
            ? geoGuessrUserId
            : Format.Sanitize(nickname).Replace("[", "\\[").Replace("]", "\\]");
        return $"[{label}](<{GeoGuessrProfileLink.For(geoGuessrUserId)}>)";
    }

    /// <summary>Why the member could not be told by DM, or <c>null</c> when nothing needs saying.</summary>
    public static string? MemberNotToldNote(MemberDmOutcome memberTold) => memberTold switch
    {
        MemberDmOutcome.DmsClosed =>
            "I couldn't DM them because they don't accept direct messages from the bot, so please let them know yourself.",
        MemberDmOutcome.LeftServer =>
            "I couldn't DM them because they're no longer on the server.",
        MemberDmOutcome.Failed =>
            "Sending them a DM failed (see the logs), so please let them know yourself.",
        _ => null,
    };
}
