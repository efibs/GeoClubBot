using UseCases.OutputPorts.Discord;
using Utilities;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// Whether the member was told by DM how their linking request ended (#545), so the admin who ended it
/// can be asked to tell them otherwise.
/// </summary>
public enum MemberDmOutcome
{
    /// <summary>No DM was meant to be sent (the member canceled their own request).</summary>
    NotSent,

    /// <summary>The DM was delivered.</summary>
    Delivered,

    /// <summary>The member does not accept DMs from the bot, or blocked it.</summary>
    DmsClosed,

    /// <summary>The member shares no server with the bot any more.</summary>
    LeftServer,

    /// <summary>Discord could not be reached or answered with an unexpected error.</summary>
    Failed,
}

internal static class MemberDm
{
    /// <summary>Reads what <see cref="IDiscordDirectMessageAccess.SendDirectMessageAsync"/> answered.</summary>
    public static MemberDmOutcome OutcomeOf(Result sent) =>
        sent.IsSuccess
            ? MemberDmOutcome.Delivered
            : sent.Error.Code switch
            {
                DiscordDmErrorCodes.Disabled => MemberDmOutcome.DmsClosed,
                DiscordDmErrorCodes.NoMutualGuild => MemberDmOutcome.LeftServer,
                _ => MemberDmOutcome.Failed,
            };
}
