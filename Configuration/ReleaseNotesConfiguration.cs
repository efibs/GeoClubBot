using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Configuration;

/// <summary>
/// Release notes for members (#573). On the first start of a new stable version the bot reads what changed
/// since the last notes it published, from the pull requests on GitHub and the issues they close, and the
/// AI writes them for members. An admin approves the draft before members see it.
/// </summary>
public partial class ReleaseNotesConfiguration : IValidatableObject
{
    public const string SectionName = "ReleaseNotes";

    /// <summary>The placeholder <see cref="Title"/> takes for the version.</summary>
    public const string VersionPlaceholder = "{version}";

    public bool Enabled { get; set; }

    /// <summary>
    /// Quartz cron expression of the check that drafts the notes when none exist yet for the running
    /// version, and retries what failed. It also runs once after start-up. Required even while the feature
    /// is off: the job scanner reads it at start-up.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public required string Schedule { get; set; }

    /// <summary>Where members see the published notes.</summary>
    public ulong? ChannelId { get; set; }

    /// <summary>Where admins get the draft, with the buttons to publish, regenerate, edit or discard it.</summary>
    public ulong? DraftChannelId { get; set; }

    /// <summary>Role pinged when the notes are published; null pings nobody.</summary>
    public ulong? PingRoleId { get; set; }

    /// <summary>Roles that may approve drafts and make one on demand, besides administrators.</summary>
    public List<ulong> AdminRoleIds { get; set; } = [];

    /// <summary>
    /// How long the AI may keep failing before the draft is made from the titles of the changes instead,
    /// counted from the first attempt. With the AI turned off, that draft is made at once.
    /// </summary>
    [Range(0, 24 * 30)]
    public int PlainDraftAfterHours { get; set; } = 24;

    /// <summary>The public GitHub repository the releases are tagged in, as <c>owner/name</c>.</summary>
    public string GitHubRepository { get; set; } = "efibs/GeoClubBot";

    /// <summary>
    /// Optional token for GitHub's API. Without one GitHub allows 60 reads an hour, which is plenty: a
    /// draft takes about two per change, and what is read is kept for a few hours.
    /// </summary>
    public string? GitHubToken { get; set; }

    /// <summary>Title of the published notes; <c>{version}</c> is the version they announce.</summary>
    public string Title { get; set; } = "🆕 What's new in version {version}";

    public ReleaseNotesAiConfiguration Ai { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Enabled && ChannelId is null)
        {
            yield return new ValidationResult($"{nameof(ChannelId)} is required while release notes are enabled.");
        }

        if (Enabled && DraftChannelId is null)
        {
            yield return new ValidationResult($"{nameof(DraftChannelId)} is required while release notes are enabled.");
        }

        if (!RepositoryPattern().IsMatch(GitHubRepository ?? string.Empty))
        {
            yield return new ValidationResult($"{nameof(GitHubRepository)} must be written as owner/name.");
        }

        if (string.IsNullOrWhiteSpace(Title))
        {
            yield return new ValidationResult($"{nameof(Title)} must not be empty.");
        }
        else if (Title.Replace(VersionPlaceholder, "999.999.999", StringComparison.Ordinal).Length > 256)
        {
            yield return new ValidationResult($"{nameof(Title)} must fit Discord's 256 characters for an embed title.");
        }

        foreach (var result in Ai.Validate(validationContext))
        {
            yield return result;
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
    private static partial Regex RepositoryPattern();
}

/// <summary>The chat requests a draft takes.</summary>
public class ReleaseNotesAiConfiguration
{
    /// <summary>
    /// How long one model may take. It replaces <c>AI:ResponseTimeoutSeconds</c> and
    /// <c>AI:OverallTimeoutSeconds</c>, since nobody waits for the notes live. Keep it times
    /// <see cref="MaxRequestsPerAttempt"/> below 15 minutes: Discord then no longer takes the reply to
    /// <c>/release-notes-admin draft</c> (the draft itself is still posted).
    /// </summary>
    public int TimeoutSeconds { get; set; } = 240;

    /// <summary>
    /// How many requests one attempt may make, each to a model that has not failed yet for these notes: a
    /// model that times out or replies with nothing usable is followed by another. Each counts towards the
    /// day's allowance.
    /// </summary>
    public int MaxRequestsPerAttempt { get; set; } = 3;

    /// <summary>
    /// Most of the prompt the descriptions of the changes may take, in characters (about 4 per token). They
    /// are shortened to fit, a release with many changes getting less of each.
    /// </summary>
    public int MaxChangeCharacters { get; set; } = 24_000;

    /// <summary>off | low | medium | high | default.</summary>
    public string Reasoning { get; set; } = "low";

    public int MaxReplyTokens { get; set; } = 8000;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (TimeoutSeconds is < 5 or > 600)
        {
            yield return new ValidationResult($"Ai:{nameof(TimeoutSeconds)} must be between 5 and 600.");
        }

        if (MaxRequestsPerAttempt is < 1 or > 10)
        {
            yield return new ValidationResult($"Ai:{nameof(MaxRequestsPerAttempt)} must be between 1 and 10.");
        }

        if (MaxChangeCharacters is < 5_000 or > 200_000)
        {
            yield return new ValidationResult($"Ai:{nameof(MaxChangeCharacters)} must be between 5000 and 200000.");
        }

        if (MaxReplyTokens is < 500 or > 64000)
        {
            yield return new ValidationResult($"Ai:{nameof(MaxReplyTokens)} must be between 500 and 64000.");
        }
    }
}
