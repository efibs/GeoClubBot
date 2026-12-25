using Discord;
using Microsoft.Extensions.Logging;

namespace GeoClubBot.Discord.Services;

/// <summary>
/// Tells only the member who used a command, button or form why it failed, even when the interaction was
/// deferred publicly (#638).
/// <para>
/// Discord turns the first follow-up after a deferral into an edit of the "is thinking…" placeholder, which
/// keeps the visibility it was deferred with: an <c>ephemeral</c> error after a public deferral is shown to the
/// whole channel. So the public placeholder is deleted first, which makes the error a message of its own.
/// </para>
/// </summary>
public static partial class PrivateErrorReply
{
    /// <summary>
    /// Sends <paramref name="message"/> to the member alone, whether or not the interaction was answered or
    /// deferred before. Removes an open public placeholder, never a result already posted nor the message a
    /// button belongs to. Throws only when the reply itself cannot be sent.
    /// </summary>
    public static async Task SendAsync(IDiscordInteraction interaction, string message, ILogger logger)
    {
        if (!interaction.HasResponded)
        {
            await interaction.RespondAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
            return;
        }

        await RemovePublicPlaceholderAsync(interaction, logger).ConfigureAwait(false);
        await interaction.FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None)
            .ConfigureAwait(false);
    }

    private static async Task RemovePublicPlaceholderAsync(IDiscordInteraction interaction, ILogger logger)
    {
        try
        {
            // Asked of Discord rather than remembered: the original response is the placeholder, the result that
            // took its place, or (for a button) the message the button is on. Only the first is "loading".
            var original = await interaction.GetOriginalResponseAsync().ConfigureAwait(false);
            if (original?.Flags is { } flags
                && flags.HasFlag(MessageFlags.Loading)
                && !flags.HasFlag(MessageFlags.Ephemeral))
            {
                await interaction.DeleteOriginalResponseAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // An error the channel can read is still better than none.
            LogPlaceholderNotRemoved(logger, ex, interaction.Id);
        }
    }

    [LoggerMessage(LogLevel.Warning,
        "Could not remove the public placeholder of interaction {InteractionId}; its error reply may be visible to the channel")]
    static partial void LogPlaceholderNotRemoved(ILogger logger, Exception ex, ulong interactionId);
}
