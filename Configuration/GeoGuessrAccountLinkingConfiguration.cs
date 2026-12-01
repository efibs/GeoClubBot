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
}
