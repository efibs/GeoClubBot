using Configuration;
using Discord;
using GeoClubBot.Discord.Services;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.Conversations;

namespace GeoClubBot.Services;

/// <summary>
/// Shows an answer as ephemeral follow-ups of a command, rendered and uploaded exactly as one posted in a
/// channel is (<see cref="AiConversationGateway"/>).
/// </summary>
public sealed partial class DiscordAiPrivateAnswerPublisher(
    IImageRelay imageRelay,
    IOptions<AiImageRelayConfiguration> relayConfiguration,
    ILogger<DiscordAiPrivateAnswerPublisher> logger) : IAiPrivateAnswerPublisher
{
    public async Task<bool> PostAsync(IDiscordInteraction interaction, AiAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(answer);

        try
        {
            await AiConversationGateway.PostPrivatelyAsync(interaction, answer, imageRelay, relayConfiguration.Value, logger)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception)
        {
            LogFailed(logger, interaction.Id, exception);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Showing a private answer to interaction {InteractionId} failed.")]
    static partial void LogFailed(ILogger logger, ulong interactionId, Exception exception);
}
