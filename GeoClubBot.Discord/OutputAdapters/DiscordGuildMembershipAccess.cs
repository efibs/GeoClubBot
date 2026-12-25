using Configuration;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;

namespace GeoClubBot.Discord.OutputAdapters;

public class DiscordGuildMembershipAccess(
    DiscordSocketClient client,
    IOptions<DiscordConfiguration> config) : IDiscordGuildMembershipAccess
{
    public async Task<bool> IsMemberAsync(ulong discordUserId, CancellationToken cancellationToken = default)
    {
        var serverId = config.Value.ServerId;

        // The socket client keeps guild members cached (GuildMembers intent + AlwaysDownloadUsers),
        // so a member found there is a lookup, not an HTTP call.
        if (client.GetGuild(serverId)?.GetUser(discordUserId) is not null)
        {
            return true;
        }

        // Not cached: the user left, or the cache is cold (gateway down, members still downloading).
        // REST is authoritative and answers null for someone who is not a member.
        var member = await client.Rest
            .GetGuildUserAsync(serverId, discordUserId, new RequestOptions { CancelToken = cancellationToken })
            .ConfigureAwait(false);
        return member is not null;
    }

    public IReadOnlyDictionary<ulong, string> GetDisplayNames(IReadOnlyCollection<ulong> discordUserIds)
    {
        var guild = client.GetGuild(config.Value.ServerId);
        var names = new Dictionary<ulong, string>();

        foreach (var discordUserId in discordUserIds)
        {
            if (guild?.GetUser(discordUserId) is { } member)
            {
                names[discordUserId] = member.DisplayName;
            }
        }

        return names;
    }
}
