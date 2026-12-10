using Entities;

namespace UseCases.OutputPorts.Discord;

/// <summary>The release notes' messages (#573): the admins' draft with its buttons, and the members' post.</summary>
public interface IReleaseNotesMessages
{
    /// <summary>Posts the draft in the draft channel; its message id, or null when it could not be posted.</summary>
    Task<ulong?> PostDraftAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Shows the draft as it stands now: its text, and whether it was published, discarded or replaced (the
    /// buttons only while it is a draft).
    /// </summary>
    Task<DraftMessageUpdate> UpdateDraftAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken = default);

    /// <summary>Posts the notes for members, pinging the configured role; the message id, or null when it could not.</summary>
    Task<ulong?> PublishAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken = default);
}

public enum DraftMessageUpdate
{
    Updated,

    /// <summary>The message (or its channel) is gone, deleted by hand: the draft has to be posted again.</summary>
    Missing,

    /// <summary>Discord could not be asked; the message may well still be there.</summary>
    Failed
}
