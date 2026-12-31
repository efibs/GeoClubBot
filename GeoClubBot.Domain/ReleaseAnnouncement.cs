namespace Entities;

/// <summary>Where the release notes for a range of versions stand (#573).</summary>
public enum ReleaseAnnouncementStatus
{
    /// <summary>No text yet: GitHub could not be read, or the AI is still being given its chances.</summary>
    Waiting = 0,

    /// <summary>Written, and waiting for an admin in the draft channel.</summary>
    Drafted,

    /// <summary>Members have seen it.</summary>
    Published,

    /// <summary>An admin threw it away; the versions it covers are not announced again.</summary>
    Discarded,

    /// <summary>A newer version came before an admin decided; that version's notes cover these changes too.</summary>
    Replaced
}

/// <summary>Who wrote the text of the notes as they stand.</summary>
public enum ReleaseNotesAuthor
{
    None = 0,

    /// <summary>The AI, from the pull requests and the issues they close.</summary>
    Ai,

    /// <summary>The bot alone, from the changes' titles, because the AI could not.</summary>
    TitleList,

    /// <summary>An admin, through the draft's Edit form.</summary>
    Admin
}

/// <summary>
/// The release notes for the changes between two versions (#573): drafted on the first start of a new
/// version, approved by an admin, then published to members. The versions are release tags; the newest
/// version published or discarded is where the next notes start.
/// </summary>
public class ReleaseAnnouncement : BaseEntity
{
    /// <summary>The wait after the first failed AI attempt; it doubles with every further failure.</summary>
    public static readonly TimeSpan FirstAiRetryDelay = TimeSpan.FromMinutes(30);

    /// <summary>How often the wait doubles: 30 min × 2⁴ = 8 h at most.</summary>
    private const int MaxAiRetryDoublings = 4;

    public int Id { get; private set; }

    /// <summary>The release tag the changes are counted from (not included).</summary>
    public string FromVersion { get; private set; } = string.Empty;

    /// <summary>The release tag the notes announce: the version that was running when they were drafted.</summary>
    public string ToVersion { get; private set; } = string.Empty;

    public ReleaseAnnouncementStatus Status { get; private set; }

    /// <summary>The notes as members will read them (Discord markdown); null while <see cref="ReleaseAnnouncementStatus.Waiting"/>.</summary>
    public string? Text { get; private set; }

    public ReleaseNotesAuthor WrittenBy { get; private set; }

    /// <summary>The model that wrote the text, when the AI did.</summary>
    public string? Model { get; private set; }

    /// <summary>Whether an admin asked for these notes, rather than a new version starting.</summary>
    public bool RequestedByAdmin { get; private set; }

    /// <summary>AI attempts that spent a request and brought no usable text.</summary>
    public int FailedAiAttempts { get; private set; }

    /// <summary>When the AI may be asked again after a failure; null when it may be asked now.</summary>
    public DateTimeOffset? NextAiAttemptAt { get; private set; }

    /// <summary>
    /// Models that failed to write these notes, passed over by later attempts (#693). Without it a slow model
    /// was asked every time: its demotion fades within the 30 minutes the next attempt waits.
    /// </summary>
    public List<string> FailedModels { get; private set; } = [];

    /// <summary>What went wrong last, for the logs and the admins.</summary>
    public string? LastError { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DraftedAt { get; private set; }

    public ulong? DraftChannelId { get; private set; }

    public ulong? DraftMessageId { get; private set; }

    public ulong? PublishedChannelId { get; private set; }

    public ulong? PublishedMessageId { get; private set; }

    /// <summary>When it was published, discarded or replaced.</summary>
    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>The admin who published or discarded it.</summary>
    public ulong? DecidedByDiscordUserId { get; private set; }

    /// <summary>The newer version whose notes took these changes over.</summary>
    public string? ReplacedByVersion { get; private set; }

    public ulong? LastEditedByDiscordUserId { get; private set; }

    public bool IsOpen => Status is ReleaseAnnouncementStatus.Waiting or ReleaseAnnouncementStatus.Drafted;

    /// <summary>Whether its versions count as announced: the next notes start after it.</summary>
    public bool IsSettled => Status is ReleaseAnnouncementStatus.Published or ReleaseAnnouncementStatus.Discarded;

    public static ReleaseAnnouncement Create(string fromVersion, string toVersion, bool requestedByAdmin, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(toVersion);

        return new ReleaseAnnouncement
        {
            FromVersion = fromVersion,
            ToVersion = toVersion,
            Status = ReleaseAnnouncementStatus.Waiting,
            RequestedByAdmin = requestedByAdmin,
            CreatedAt = now
        };
    }

    /// <summary>Whether the AI may be asked now: it has not failed, or its wait is over.</summary>
    public bool MayAskAi(DateTimeOffset now) => NextAiAttemptAt is not { } next || next <= now;

    /// <summary>
    /// Records an AI attempt that spent a request and brought nothing usable. The next one waits
    /// <see cref="FirstAiRetryDelay"/>, then twice as long after every further failure: 30 min, 1 h, 2 h, 4 h, then
    /// every 8 h.
    /// </summary>
    public void RecordFailedAiAttempt(string error, DateTimeOffset now)
    {
        FailedAiAttempts++;
        var exponent = Math.Min(FailedAiAttempts - 1, MaxAiRetryDoublings);
        NextAiAttemptAt = now + FirstAiRetryDelay * Math.Pow(2, exponent);
        LastError = error;
    }

    /// <summary>Replaces the models later attempts pass over.</summary>
    public void RememberFailedModels(IEnumerable<string> models)
    {
        ArgumentNullException.ThrowIfNull(models);

        FailedModels = [.. models.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Records a failure that cost no AI request (GitHub unreachable, no model free, posting failed).</summary>
    public void RecordError(string error) => LastError = error;

    /// <summary>Gives it its text. The draft message is posted next; a draft whose post failed keeps its text.</summary>
    public void Draft(string text, ReleaseNotesAuthor writtenBy, string? model, DateTimeOffset now)
    {
        EnsureOpen();
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        Text = text;
        WrittenBy = writtenBy;
        Model = writtenBy == ReleaseNotesAuthor.Ai ? model : null;
        Status = ReleaseAnnouncementStatus.Drafted;
        DraftedAt ??= now;

        // A title list stands in for the AI, and the admins are told why.
        if (writtenBy != ReleaseNotesAuthor.TitleList)
        {
            LastError = null;
        }
    }

    public void AttachDraftMessage(ulong channelId, ulong messageId)
    {
        DraftChannelId = channelId;
        DraftMessageId = messageId;
    }

    public void Edit(string text, ulong editedByDiscordUserId)
    {
        EnsureDrafted();
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        Text = text;
        WrittenBy = ReleaseNotesAuthor.Admin;
        Model = null;
        LastEditedByDiscordUserId = editedByDiscordUserId;
    }

    public void Publish(ulong channelId, ulong messageId, ulong publishedByDiscordUserId, DateTimeOffset now)
    {
        EnsureDrafted();

        Status = ReleaseAnnouncementStatus.Published;
        PublishedChannelId = channelId;
        PublishedMessageId = messageId;
        DecidedByDiscordUserId = publishedByDiscordUserId;
        DecidedAt = now;
    }

    public void Discard(ulong discardedByDiscordUserId, DateTimeOffset now)
    {
        EnsureOpen();

        Status = ReleaseAnnouncementStatus.Discarded;
        DecidedByDiscordUserId = discardedByDiscordUserId;
        DecidedAt = now;
    }

    public void ReplaceBy(string newerVersion, DateTimeOffset now)
    {
        EnsureOpen();
        ArgumentException.ThrowIfNullOrWhiteSpace(newerVersion);

        Status = ReleaseAnnouncementStatus.Replaced;
        ReplacedByVersion = newerVersion;
        DecidedAt = now;
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"The release notes {FromVersion} → {ToVersion} are already {Status}.");
        }
    }

    private void EnsureDrafted()
    {
        if (Status != ReleaseAnnouncementStatus.Drafted)
        {
            throw new InvalidOperationException($"The release notes {FromVersion} → {ToVersion} are {Status}, not drafted.");
        }
    }

    private ReleaseAnnouncement()
    {
    }
}
