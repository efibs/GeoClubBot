using Discord;
using MediatR;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;

/// <summary>
/// The one way the bot asks before a destructive action (#657): a private question with Yes and Cancel. The
/// exception is revoking all strikes, which wants a typed confirmation.
/// </summary>
public interface IConfirmationPrompts
{
    /// <summary>
    /// Asks whoever used <paramref name="interaction"/>, which must be answered or deferred already (privately,
    /// or Discord shows the question to the channel).
    /// </summary>
    Task AskAsync(IDiscordInteraction interaction, ConfirmationQuestion question);

    /// <summary>Handles a press of Yes or Cancel; <paramref name="interaction"/> is the deferred press.</summary>
    Task AnswerAsync(IDiscordInteraction interaction, string id, bool yes, ISender mediator, CancellationToken cancellationToken);
}
