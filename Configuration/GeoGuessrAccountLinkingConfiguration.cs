using System.ComponentModel.DataAnnotations;

namespace Configuration;

public class GeoGuessrAccountLinkingConfiguration
{
    public const string SectionName = "GeoGuessrAccountLinking";

    [Required]
    public required ulong AdminChannelId { get; set; }

    [Required]
    public required ulong HasLinkedRoleId { get; set; }

    /// <summary>
    /// Whether the start-up sync is followed by a sweep that unlinks linked members who left the server
    /// while the bot was offline, and cancels such members' pending requests (#543).
    /// </summary>
    public bool UnlinkDepartedOnStartup { get; set; } = true;

    /// <summary>
    /// The most members a sweep for departed members ends things for. When more look gone, something is
    /// probably wrong (a Discord outage, the wrong server), so the sweep changes nothing and logs an error;
    /// <c>/gg-account-link-admin unlink-departed ignore-limit:true</c> overrides it.
    /// </summary>
    [Range(0, int.MaxValue)]
    public int MaxDepartedMembersPerSweep { get; set; } = 5;

    /// <summary>
    /// Whether pending linking requests older than <see cref="RequestLifetimeDays"/> are canceled on
    /// <see cref="ExpirySchedule"/>: the member is told by DM and the admins by a short message (#546).
    /// </summary>
    public bool ExpireStaleRequests { get; set; } = true;

    /// <summary>How many days a pending linking request lasts before it expires.</summary>
    [Range(1, 3650)]
    public int RequestLifetimeDays { get; set; } = 7;

    /// <summary>Cron schedule (UTC) of the job that expires stale linking requests.</summary>
    [Required(AllowEmptyStrings = false)]
    public string ExpirySchedule { get; set; } = "0 0 4 ? * * *";

    public TimeSpan RequestLifetime => TimeSpan.FromDays(RequestLifetimeDays);
}
