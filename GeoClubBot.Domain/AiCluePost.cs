namespace Entities;

/// <summary>
/// A clue of the day that was posted, or turned down by the vision check (#555): which indexed chunk,
/// when, where. Kept so the same clue is neither posted nor looked at again for a while, and so a later
/// look at the channel can say what each post was.
/// </summary>
public class AiCluePost : BaseEntity
{
    public int Id { get; private set; }

    /// <summary>The index point the clue was drawn from.</summary>
    public Guid ChunkId { get; private set; }

    /// <summary>The guide the clue came from, as cited under the post.</summary>
    public string SourceUrl { get; private set; } = string.Empty;

    public ulong ChannelId { get; private set; }

    /// <summary>The message posted, when it was; null when the post failed after the clue was chosen.</summary>
    public ulong? MessageId { get; private set; }

    public DateTimeOffset PostedAtUtc { get; private set; }

    /// <summary>Why the vision check turned the clue down, in the model's words; null for a clue posted, or meant to be.</summary>
    public string? RejectedReason { get; private set; }

    /// <summary>Longest reason kept.</summary>
    public const int MaxRejectedReasonLength = 300;

    public static AiCluePost Create(Guid chunkId, string sourceUrl, ulong channelId, ulong? messageId, DateTimeOffset postedAtUtc) =>
        new()
        {
            ChunkId = chunkId,
            SourceUrl = sourceUrl,
            ChannelId = channelId,
            MessageId = messageId,
            PostedAtUtc = postedAtUtc
        };

    /// <summary>A clue the vision check turned down: never posted, and not looked at again for a while.</summary>
    public static AiCluePost Rejected(Guid chunkId, string sourceUrl, ulong channelId, string reason, DateTimeOffset checkedAtUtc)
    {
        var flat = string.IsNullOrWhiteSpace(reason) ? "turned down" : reason.Trim();
        return new AiCluePost
        {
            ChunkId = chunkId,
            SourceUrl = sourceUrl,
            ChannelId = channelId,
            MessageId = null,
            PostedAtUtc = checkedAtUtc,
            RejectedReason = flat.Length <= MaxRejectedReasonLength ? flat : flat[..MaxRejectedReasonLength]
        };
    }

    private AiCluePost()
    {
    }
}
