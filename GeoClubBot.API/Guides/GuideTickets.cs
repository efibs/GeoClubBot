using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace GeoClubBot.Guides;

/// <summary>
/// Tickets that stand in the address of an opened guide, because pages, scripts and pictures in an
/// iframe cannot send the activity's bearer token. A ticket only says who is asking and for which guide;
/// whether they may read it is decided anew at every request (<see cref="GuideAccess"/>).
/// </summary>
public sealed class GuideTickets(IDataProtectionProvider dataProtection, TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    private readonly IDataProtector _protector = dataProtection.CreateProtector("GeoClubBot.Guides.Ticket.v1");

    public string Issue(string guideKey, ulong discordUserId)
    {
        var expiresAt = (timeProvider.GetUtcNow() + Lifetime).ToUnixTimeSeconds();

        return _protector.Protect(string.Create(CultureInfo.InvariantCulture, $"{guideKey}|{discordUserId}|{expiresAt}"));
    }

    /// <summary>The Discord user the ticket was issued to; null when it is forged, expired or for another guide.</summary>
    public ulong? Read(string ticket, string guideKey)
    {
        string content;
        try
        {
            content = _protector.Unprotect(ticket);
        }
        catch (CryptographicException)
        {
            return null;
        }

        return content.Split('|') is [var key, var user, var expiry]
               && key == guideKey
               && ulong.TryParse(user, CultureInfo.InvariantCulture, out var discordUserId)
               && long.TryParse(expiry, CultureInfo.InvariantCulture, out var expiresAt)
               && timeProvider.GetUtcNow().ToUnixTimeSeconds() < expiresAt
            ? discordUserId
            : null;
    }

    /// <summary>Keeps tickets out of the exported traces.</summary>
    public static void HideInTrace(Activity activity, HttpRequest request)
    {
        if (GuideEndpoints.TryReadGuidePath(request.Path, out var key, out var rest))
        {
            activity.SetTag("url.path", $"{GuideEndpoints.Prefix}/{key}/s/-{rest}");
        }
    }
}
