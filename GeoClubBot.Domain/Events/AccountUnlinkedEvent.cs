using MediatR;

namespace Entities.Events;

/// <param name="Reason">Why the link ended; decides how the member's private channel is archived (#544).</param>
public record AccountUnlinkedEvent(string UserId, string Nickname, ulong DiscordUserId, AccountUnlinkReason Reason)
    : INotification;

/// <summary>Why a GeoGuessr account was unlinked from its Discord user.</summary>
public enum AccountUnlinkReason
{
    /// <summary>An admin removed the link (slash command or dashboard).</summary>
    Admin,

    /// <summary>The Discord user left the server (#539), seen live or caught up after start-up (#543).</summary>
    LeftServer
}
