namespace UseCases.OutputPorts.Discord;

public interface IDiscordGuildMembershipAccess
{
    /// <summary>
    /// Whether the Discord user is currently a member of the configured guild. Asks Discord itself
    /// when the gateway's member cache does not know the user, so a cold or disconnected cache never
    /// reads as "left"; throws when Discord cannot be reached at all.
    /// </summary>
    Task<bool> IsMemberAsync(ulong discordUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The names on the server of those of the given users the gateway's member cache knows. Never asks
    /// Discord, so it is cheap for many users; whoever left, or a cold cache, is missing from the answer.
    /// </summary>
    IReadOnlyDictionary<ulong, string> GetDisplayNames(IReadOnlyCollection<ulong> discordUserIds);
}
