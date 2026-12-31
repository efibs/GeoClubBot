using System.Globalization;
using Configuration;
using Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Releases;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>How hard a run tries to give the notes their text.</summary>
public enum ReleaseNotesDraftMode
{
    /// <summary>
    /// The start-up and scheduled runs: the AI only once its wait after a failure is over, and the title list
    /// once <see cref="ReleaseNotesConfiguration.PlainDraftAfterHours"/> have passed, or at once with the AI off.
    /// </summary>
    Scheduled,

    /// <summary>An admin asked for a draft: the AI at once, and the title list right away if it cannot write them.</summary>
    OnDemand,

    /// <summary>An admin pressed Regenerate: the AI at once; a draft it cannot rewrite keeps its text.</summary>
    Regenerate
}

/// <param name="Shown">Whether the notes now have text and a draft message admins can act on.</param>
/// <param name="Problem">What kept the AI from writing them, or the draft from being shown, in an admin's words.</param>
public sealed record ReleaseNotesDraftResult(bool Shown, string? Problem);

/// <summary>
/// The steps every release-notes use case shares (#573): finding where the next notes start, reading the
/// changes, having the AI write them (or the bot list their titles), and showing the draft to the admins.
/// Saves as it goes, so a draft that was posted is never posted twice.
/// </summary>
public sealed partial class ReleaseNotesDrafting(
    IReleaseHistoryReader history,
    IBotFeatureDirectory features,
    ReleaseNotesWriter writer,
    IReleaseNotesMessages messages,
    IUnitOfWork unitOfWork,
    IOptions<ReleaseNotesConfiguration> configuration,
    IOptions<AiConfiguration> aiConfiguration,
    TimeProvider timeProvider,
    ILogger<ReleaseNotesDrafting> logger)
{
    /// <summary>The newest version whose notes were published or discarded, below <paramref name="below"/> when given.</summary>
    public static (ReleaseVersion Version, string Tag)? LastSettled(IEnumerable<ReleaseAnnouncement> all, ReleaseVersion? below = null) =>
        Versions(all.Where(notes => notes.IsSettled).Select(notes => notes.ToVersion), below);

    /// <summary>The newest stable release tagged before <paramref name="version"/>: where the very first notes start.</summary>
    public async Task<Result<string>> ReadPreviousTagAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        var tags = await history.ReadTagsAsync(cancellationToken).ConfigureAwait(false);
        if (tags.IsFailure)
        {
            return tags.Error;
        }

        return Versions(tags.Value, version) is { } previous
            ? previous.Tag
            : Error.NotFound("release_notes.no_previous_release",
                string.Create(CultureInfo.InvariantCulture, $"No release is tagged before {version}."));
    }

    /// <summary>
    /// Gives the notes their text when they have none, or new text when regenerating, then shows the draft to
    /// the admins, posting it if it was never posted (or its message is gone).
    /// </summary>
    public async Task<ReleaseNotesDraftResult> AdvanceAsync(ReleaseAnnouncement notes, ReleaseNotesDraftMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notes);

        string? problem = null;
        if (notes.Status == ReleaseAnnouncementStatus.Waiting || mode == ReleaseNotesDraftMode.Regenerate)
        {
            problem = await WriteAsync(notes, mode, cancellationToken).ConfigureAwait(false);
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (notes.Status != ReleaseAnnouncementStatus.Drafted)
        {
            return new ReleaseNotesDraftResult(false, problem ?? notes.LastError);
        }

        var shown = await ShowDraftAsync(notes, cancellationToken).ConfigureAwait(false);
        return shown
            ? new ReleaseNotesDraftResult(true, problem)
            : new ReleaseNotesDraftResult(false, notes.LastError);
    }

    /// <summary>
    /// Marks open notes as taken over by a newer version's, whose draft covers their changes too, and shows it on
    /// their drafts. Saves before editing the messages.
    /// </summary>
    public async Task ReplaceAsync(IReadOnlyCollection<ReleaseAnnouncement> older, string newerVersion, CancellationToken cancellationToken)
    {
        if (older.Count == 0)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        foreach (var notes in older)
        {
            notes.ReplaceBy(newerVersion, now);
            LogReplaced(logger, notes.FromVersion, notes.ToVersion, newerVersion);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var notes in older.Where(notes => notes.DraftMessageId is not null))
        {
            await messages.UpdateDraftAsync(notes, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Shows the draft as it stands, posting it again when its message is gone (deleted by hand).</summary>
    public async Task<bool> ShowDraftAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken)
    {
        if (notes.DraftMessageId is not null)
        {
            switch (await messages.UpdateDraftAsync(notes, cancellationToken).ConfigureAwait(false))
            {
                case DraftMessageUpdate.Updated:
                    return true;
                case DraftMessageUpdate.Failed:
                    // Posting again could leave two drafts; the old one is likely still there.
                    notes.RecordError("the draft message could not be updated");
                    await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return false;
            }
        }

        var messageId = await messages.PostDraftAsync(notes, cancellationToken).ConfigureAwait(false);
        if (messageId is { } id && configuration.Value.DraftChannelId is { } channelId)
        {
            notes.AttachDraftMessage(channelId, id);
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            LogDraftPosted(logger, notes.FromVersion, notes.ToVersion, notes.WrittenBy);
            return true;
        }

        notes.RecordError("the draft could not be posted in the draft channel");
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogDraftNotPosted(logger, notes.FromVersion, notes.ToVersion);
        return false;
    }

    /// <summary>Tries to give the notes text; returns what kept the AI from writing them, if anything did.</summary>
    private async Task<string?> WriteAsync(ReleaseAnnouncement notes, ReleaseNotesDraftMode mode, CancellationToken cancellationToken)
    {
        var changes = await history.ReadChangesAsync(notes.FromVersion, notes.ToVersion, cancellationToken).ConfigureAwait(false);
        if (changes.IsFailure)
        {
            var problem = $"GitHub could not be read: {changes.Error.Message}";
            notes.RecordError(problem);
            LogHistoryUnreadable(logger, notes.FromVersion, notes.ToVersion, changes.Error.Code, changes.Error.Message);
            return problem;
        }

        var now = timeProvider.GetUtcNow();
        var set = ReleaseChangeSet.From(changes.Value);
        if (set.Changes.Count == 0)
        {
            // Only dependency updates, or nothing: there is nothing for the AI to put in words.
            notes.Draft(ReleaseNotesText.TitleList(set), ReleaseNotesAuthor.TitleList, null, now);
            return null;
        }

        var ai = aiConfiguration.Value;
        string? reason;
        if (!ai.Active)
        {
            reason = "the AI is turned off";
            notes.RecordError(reason);
        }
        else if (mode == ReleaseNotesDraftMode.Scheduled && !notes.MayAskAi(now))
        {
            reason = notes.LastError;
        }
        else
        {
            var request = new ReleaseNotesRequest(notes.FromVersion, notes.ToVersion, set, features.Read() ?? BotFeatureOverview.Empty);
            var outcome = await writer.WriteAsync(request, notes.FailedModels, cancellationToken).ConfigureAwait(false);
            if (outcome.FailedModels is { } failedModels)
            {
                notes.RememberFailedModels(failedModels);
            }

            reason = outcome.Reason;
            switch (outcome.Kind)
            {
                case ReleaseNotesWriteKind.Written:
                    notes.Draft(outcome.Text!, ReleaseNotesAuthor.Ai, outcome.Model, now);
                    return null;
                case ReleaseNotesWriteKind.Failed when notes.Status == ReleaseAnnouncementStatus.Waiting:
                    notes.RecordFailedAiAttempt(reason ?? "the AI could not write them", now);
                    LogAiFailed(logger, notes.ToVersion, notes.FailedAiAttempts, notes.NextAiAttemptAt);
                    break;
                default:
                    notes.RecordError(reason ?? "the AI could not write them");
                    break;
            }
        }

        if (notes.Status == ReleaseAnnouncementStatus.Waiting && MayListTitles(notes, mode, ai, now))
        {
            notes.Draft(ReleaseNotesText.TitleList(set), ReleaseNotesAuthor.TitleList, null, now);
            LogTitleList(logger, notes.ToVersion, reason ?? "unknown");
        }

        return reason;
    }

    private bool MayListTitles(ReleaseAnnouncement notes, ReleaseNotesDraftMode mode, AiConfiguration ai, DateTimeOffset now) =>
        mode == ReleaseNotesDraftMode.OnDemand
        || !ai.Active
        || now - notes.CreatedAt >= TimeSpan.FromHours(configuration.Value.PlainDraftAfterHours);

    private static (ReleaseVersion Version, string Tag)? Versions(IEnumerable<string> tags, ReleaseVersion? below)
    {
        (ReleaseVersion Version, string Tag)? newest = null;
        foreach (var tag in tags)
        {
            var version = ReleaseVersion.Parse(tag);
            if (version is not { IsStable: true }
                || (below is not null && version >= below)
                || (newest is { } known && version <= known.Version))
            {
                continue;
            }

            newest = (version, tag);
        }

        return newest;
    }

    [LoggerMessage(LogLevel.Information, "Release notes {From} → {To}: draft posted (written by {WrittenBy}).")]
    static partial void LogDraftPosted(ILogger logger, string from, string to, ReleaseNotesAuthor writtenBy);

    [LoggerMessage(LogLevel.Warning, "Release notes {From} → {To}: the draft could not be posted; the next run tries again.")]
    static partial void LogDraftNotPosted(ILogger logger, string from, string to);

    [LoggerMessage(LogLevel.Warning, "Release notes {From} → {To}: GitHub could not be read ({Code}): {Reason}")]
    static partial void LogHistoryUnreadable(ILogger logger, string from, string to, string code, string reason);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: AI attempt {Attempt} failed; the next one not before {NextAttempt}.")]
    static partial void LogAiFailed(ILogger logger, string version, int attempt, DateTimeOffset? nextAttempt);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: drafted from the changes' titles, because {Reason}.")]
    static partial void LogTitleList(ILogger logger, string version, string reason);

    [LoggerMessage(LogLevel.Information, "Release notes {From} → {To} replaced by those for {Newer}.")]
    static partial void LogReplaced(ILogger logger, string from, string to, string newer);
}
