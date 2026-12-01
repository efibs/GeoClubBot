using Microsoft.Extensions.Logging;
using UseCases.OutputPorts.Discord;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// Deletes a linking request's message in the admins' channel once the request has ended, however it
/// ended (#542). Best effort: the request is gone either way, and a message an admin already deleted
/// must not undo that.
/// </summary>
internal static partial class AccountLinkingAdminMessage
{
    /// <param name="storedMessageId">The id recorded on the request (requests since #539).</param>
    /// <param name="knownMessageId">
    /// The message the caller knows, e.g. the one whose button was pressed; used when none was recorded.
    /// </param>
    public static async Task DeleteAsync(
        IDiscordMessageAccess messages,
        ulong adminChannelId,
        ulong? storedMessageId,
        ulong? knownMessageId,
        ulong discordUserId,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var messageId = storedMessageId ?? knownMessageId;
        if (messageId is null)
        {
            // Requests made before the message id was recorded keep their message when they end
            // outside its buttons; the buttons then answer that there is no such request.
            LogAdminMessageUnknown(logger, discordUserId);
            return;
        }

        try
        {
            await messages
                .DeleteMessageAsync(messageId.Value, adminChannelId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogAdminMessageDeleteFailed(logger, ex, messageId.Value, discordUserId);
        }
    }

    [LoggerMessage(LogLevel.Information,
        "The ended linking request of Discord user {DiscordUserId} has no recorded admin message; it stays in the admin channel.")]
    static partial void LogAdminMessageUnknown(ILogger logger, ulong discordUserId);

    [LoggerMessage(LogLevel.Warning,
        "Could not delete admin message {MessageId} of the ended linking request of Discord user {DiscordUserId}.")]
    static partial void LogAdminMessageDeleteFailed(ILogger logger, Exception ex, ulong messageId, ulong discordUserId);
}
