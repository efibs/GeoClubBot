using Configuration;
using Discord;
using UseCases.UseCases.GeoGuessrAccountLinking;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;

/// <summary>What a member reads while linking their own account (#639).</summary>
public static class AccountLinkingMemberReplies
{
    public const string WrongLink =
        $"{GeoGuessrProfileLink.InvalidMessage}\n\n" +
        "To get it: in GeoGuessr, open **Profile** (top right), click the share button left of *EDIT AVATAR* and copy the link.";

    public const string AlreadyLinkedToYou = "This GeoGuessr account is already linked to you, so there is nothing left to do.";

    public const string Canceled =
        "Your linking request is canceled, and its password no longer works. You can start a new one with `/gg-account link`.";

    /// <summary>"End", because the question's other button is called Cancel.</summary>
    public static string CancelQuestion(string geoGuessrUserId) =>
        $"End your request to link the GeoGuessr account {Account(geoGuessrUserId)}? " +
        "This can't be undone: its password stops working, and you would have to start again.";

    public const string NothingToCancel = "You have no open linking request, so there is nothing to cancel.";

    /// <param name="displayName">Their name on this server; <c>null</c> when they are not in the server cache.</param>
    public static string LinkedToSomeoneElse(ulong discordUserId, string? displayName) =>
        $"This GeoGuessr account is already linked to {(displayName is null ? $"<@{discordUserId}>" : $"**{Format.Sanitize(displayName)}**")}. " +
        "Please contact an admin if you think this is a mistake.";

    public static string YouAreLinkedToAnother(string nickname) =>
        $"You are already linked to the GeoGuessr account **{Format.Sanitize(nickname)}**. " +
        "Please contact an admin if you want to change that.";

    public static string OtherRequestOpen(string geoGuessrUserId) =>
        $"You already have an open linking request for another GeoGuessr account, {Account(geoGuessrUserId)}. " +
        "Cancel it with `/gg-account cancel`, then try again.";

    /// <summary>The steps left to the member, with their one-time password.</summary>
    /// <param name="alreadyStarted">They had asked before and see their password again.</param>
    public static string NextSteps(
        string geoGuessrUserId,
        string oneTimePassword,
        IReadOnlyList<AccountLinkingAdmin> admins,
        bool alreadyStarted) =>
        (alreadyStarted
            ? $"You already asked to link the GeoGuessr account {Account(geoGuessrUserId)}. Two steps are left:\n"
            : $"Almost done! Two steps are left to link the GeoGuessr account {Account(geoGuessrUserId)}:\n") +
        $"1. Copy your one-time password: `{oneTimePassword}`\n" +
        $"2. **In GeoGuessr**, send it as a direct message to {AdminsToMessage(admins)}.\n\n" +
        "An admin then completes the link, and I let you know. Never post the password here on Discord.\n" +
        "Changed your mind? Use `/gg-account cancel`.";

    private static string AdminsToMessage(IReadOnlyList<AccountLinkingAdmin> admins)
    {
        var links = admins
            .Select(admin => $"[{Format.Sanitize(admin.Name)}](<{GeoGuessrProfileLink.For(admin.GeoGuessrUserId)}>)")
            .ToList();

        return links.Count switch
        {
            0 => "an admin of this server",
            1 => links[0],
            _ => $"{string.Join(", ", links[..^1])} or {links[^1]}",
        };
    }

    private static string Account(string geoGuessrUserId) =>
        $"[{geoGuessrUserId}](<{GeoGuessrProfileLink.For(geoGuessrUserId)}>)";
}
