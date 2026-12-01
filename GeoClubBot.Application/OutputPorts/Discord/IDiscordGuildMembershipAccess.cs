namespace UseCases.OutputPorts.Discord;

public interface IDiscordGuildMembershipAccess
{
    /// <summary>
    /// Whether the Discord user is currently a member of the configured guild. Asks Discord itself
    /// when the gateway's member cache does not know the user, so a cold or disconnected cache never
    /// reads as "left"; throws when Discord cannot be reached at all.
    /// </summary>
    Task<bool> IsMemberAsync(ulong discordUserId, CancellationToken cancellationToken = default);
}
