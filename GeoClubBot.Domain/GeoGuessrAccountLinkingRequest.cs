namespace Entities;

public class GeoGuessrAccountLinkingRequest : BaseEntity
{
    public ulong DiscordUserId { get; private set; }

    public string GeoGuessrUserId { get; private set; } = string.Empty;

    public string OneTimePassword { get; private set; } = string.Empty;

    /// <summary>
    /// The request's message (with the Complete/Cancel buttons) in the admins' linking channel, so it
    /// can be deleted when the request ends without an admin pressing those buttons. Null for requests
    /// made before this was recorded, or when posting the message failed.
    /// </summary>
    public ulong? AdminMessageId { get; private set; }

    /// <summary>
    /// When the member started the request, from which it expires (#546). Requests made before this was
    /// recorded count from the deploy that added it.
    /// </summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <param name="createdAt">When the request was started; now when omitted.</param>
    public static GeoGuessrAccountLinkingRequest Create(
        ulong discordUserId,
        string geoGuessrUserId,
        string oneTimePassword,
        DateTimeOffset? createdAt = null)
    {
        return new GeoGuessrAccountLinkingRequest
        {
            DiscordUserId = discordUserId,
            GeoGuessrUserId = geoGuessrUserId,
            OneTimePassword = oneTimePassword,
            CreatedAt = (createdAt ?? DateTimeOffset.UtcNow).ToUniversalTime()
        };
    }

    /// <summary>Whether the request is at least <paramref name="lifetime"/> old at <paramref name="now"/>.</summary>
    public bool HasExpired(DateTimeOffset now, TimeSpan lifetime) => now - CreatedAt >= lifetime;

    public void RecordAdminMessage(ulong messageId) => AdminMessageId = messageId;

    public bool Matches(string oneTimePassword) => OneTimePassword == oneTimePassword;

    private GeoGuessrAccountLinkingRequest()
    {
    }
}
