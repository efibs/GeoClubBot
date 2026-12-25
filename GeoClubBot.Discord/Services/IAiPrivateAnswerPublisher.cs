using Discord;
using UseCases.UseCases.AI.Conversations;

namespace GeoClubBot.Discord.Services;

/// <summary>
/// Shows something shaped like an AI answer — text, pictures, a source list — only to the member whose
/// command asked for it, as ephemeral follow-ups (<c>/ai review private:True</c>, #651). Discord lets nobody
/// reply or react to those, so no message id is handed out: there is no conversation or rating to record.
/// </summary>
public interface IAiPrivateAnswerPublisher
{
    /// <summary>Whether the whole answer was shown.</summary>
    Task<bool> PostAsync(IDiscordInteraction interaction, AiAnswer answer);
}
