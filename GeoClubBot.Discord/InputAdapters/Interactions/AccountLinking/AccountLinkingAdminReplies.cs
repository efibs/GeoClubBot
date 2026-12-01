using UseCases.UseCases.GeoGuessrAccountLinking;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;

/// <summary>The admin's replies when they end a linking request, with a note when the member wasn't told (#545).</summary>
public static class AccountLinkingAdminReplies
{
    public const string Completed = "Account linking was successful.";
    public const string Canceled = "Account linking was successfully canceled.";

    public static string For(string reply, MemberDmOutcome memberTold) =>
        MemberNotToldNote(memberTold) is { } note ? $"{reply}\n{note}" : reply;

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
