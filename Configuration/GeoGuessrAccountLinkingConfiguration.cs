using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Configuration;

public partial class GeoGuessrAccountLinkingConfiguration : IValidatableObject
{
    public const string SectionName = "GeoGuessrAccountLinking";

    [Required]
    public required ulong AdminChannelId { get; set; }

    [Required]
    public required ulong HasLinkedRoleId { get; set; }

    /// <summary>
    /// The admins members may send their one-time password to, named with a link to their GeoGuessr profile
    /// (#639). Empty: members are told to message "an admin".
    /// </summary>
    public List<AccountLinkingAdmin> Admins { get; set; } = [];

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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        for (var i = 0; i < Admins.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Admins[i].Name))
            {
                yield return new ValidationResult(
                    $"{SectionName}:{nameof(Admins)}:{i}:{nameof(AccountLinkingAdmin.Name)} must not be empty.",
                    [nameof(Admins)]);
            }

            if (!GeoGuessrUserIdRegex().IsMatch(Admins[i].GeoGuessrUserId ?? string.Empty))
            {
                yield return new ValidationResult(
                    $"{SectionName}:{nameof(Admins)}:{i}:{nameof(AccountLinkingAdmin.GeoGuessrUserId)} must be the 24 " +
                    "characters (0-9, a-f) at the end of the admin's GeoGuessr profile link.",
                    [nameof(Admins)]);
            }
        }
    }

    [GeneratedRegex(@"^[0-9a-f]{24}\z")]
    private static partial Regex GeoGuessrUserIdRegex();
}

/// <summary>An admin members may send their one-time password to, inside GeoGuessr.</summary>
public class AccountLinkingAdmin
{
    /// <summary>The name members see.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The end of their GeoGuessr profile link.</summary>
    public string GeoGuessrUserId { get; set; } = string.Empty;
}
