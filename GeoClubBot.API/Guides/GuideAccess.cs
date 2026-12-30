using Configuration;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;

namespace GeoClubBot.Guides;

/// <summary>
/// Decides who may read which guide: holders of one of its roles, and Discord administrators. Fails
/// closed like the port behind it: a stranger to the guild or a disconnected gateway reads nothing.
/// </summary>
public sealed class GuideAccess(
    IDiscordMemberPermissionAccess permissions,
    IHostEnvironment environment,
    IOptions<DiscordActivityConfiguration> config)
{
    /// <summary>The guides the member may read, in the configured order.</summary>
    public async Task<IReadOnlyList<GuideConfiguration>> ReadableByAsync(
        ulong discordUserId,
        CancellationToken cancellationToken = default)
    {
        var readable = new List<GuideConfiguration>();
        foreach (var guide in config.Value.Guides)
        {
            if (await MayReadAsync(guide, discordUserId, cancellationToken).ConfigureAwait(false))
            {
                readable.Add(guide);
            }
        }

        return readable;
    }

    /// <summary>The guide, or null when there is none with this key or the member may not read it.</summary>
    public async Task<GuideConfiguration?> FindReadableAsync(
        string key,
        ulong discordUserId,
        CancellationToken cancellationToken = default)
    {
        var guide = config.Value.Guides.Find(g => g.Key == key);

        return guide is not null && await MayReadAsync(guide, discordUserId, cancellationToken).ConfigureAwait(false)
            ? guide
            : null;
    }

    private async Task<bool> MayReadAsync(GuideConfiguration guide, ulong discordUserId, CancellationToken cancellationToken)
    {
        // The same local-development opt-in as the admin area's (ActivityAdminAuthorizationHandler).
        if (environment.IsDevelopment() && config.Value.DevUserIsAdmin && config.Value.DevUserId == discordUserId)
        {
            return true;
        }

        return await permissions
            .IsAdministratorOrHasAnyRoleAsync(discordUserId, guide.RoleIds, cancellationToken)
            .ConfigureAwait(false);
    }
}
