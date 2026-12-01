namespace UseCases.UseCases.MemberPrivateChannels;

/// <summary>Why a member's private channel is being archived.</summary>
public enum PrivateChannelArchiveReason
{
    /// <summary>The member is in none of our clubs any more.</summary>
    LeftClub,

    /// <summary>The member left the Discord server, which ended their account link (#544).</summary>
    LeftServer,

    /// <summary>An admin removed the member's account link (#544).</summary>
    Unlinked
}

/// <summary>The message posted into a private channel as it is archived.</summary>
public static class PrivateChannelArchiveNotice
{
    // Deliberately no mention: nobody wants a ping for having been kicked or unlinked.
    public static string For(PrivateChannelArchiveReason reason, string nickname, DateTimeOffset deletionDate) =>
        reason switch
        {
            PrivateChannelArchiveReason.LeftServer =>
                $"{nickname} left the Discord server, so their account link was removed and this channel has been " +
                $"archived. If they don't rejoin and link again, it will be deleted on {deletionDate:yyyy-MM-dd}.",
            PrivateChannelArchiveReason.Unlinked =>
                $"{nickname}'s account link was removed, so this channel has been archived. It stays readable for " +
                $"both sides, so we can still talk here. If they don't link again, it will be deleted on " +
                $"{deletionDate:yyyy-MM-dd}.",
            _ =>
                $"{nickname} is no longer in one of our clubs, so this channel has been archived. It stays readable " +
                "for both sides, so we can still talk here. If nobody rejoins a club it will be deleted on " +
                $"{deletionDate:yyyy-MM-dd}."
        };
}
