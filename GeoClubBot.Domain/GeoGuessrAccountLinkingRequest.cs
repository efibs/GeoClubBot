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

    public static GeoGuessrAccountLinkingRequest Create(
        ulong discordUserId,
        string geoGuessrUserId,
        string oneTimePassword)
    {
        return new GeoGuessrAccountLinkingRequest
        {
            DiscordUserId = discordUserId,
            GeoGuessrUserId = geoGuessrUserId,
            OneTimePassword = oneTimePassword
        };
    }

    public void RecordAdminMessage(ulong messageId) => AdminMessageId = messageId;

    public bool Matches(string oneTimePassword) => OneTimePassword == oneTimePassword;

    private GeoGuessrAccountLinkingRequest()
    {
    }
}
