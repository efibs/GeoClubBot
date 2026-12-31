using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.Abstractions;
using UseCases.OutputPorts.Releases;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>
/// An admin asks for release notes now (#573): to try the feature out, to redo notes that were discarded, or
/// for a chosen range of versions. Without versions, the notes run from the last ones published (or
/// discarded) to the running version, as the automatic draft would. Open notes up to that version are taken
/// over by the new draft.
/// </summary>
/// <param name="FromVersion">The release to count from (not included); null for where the last notes ended.</param>
/// <param name="ToVersion">The release to announce; null for the running version.</param>
public sealed record DraftReleaseNotesCommand(ulong RequestedByDiscordUserId, string? FromVersion = null, string? ToVersion = null)
    : ICommand<Result<ReleaseNotesDraftOutcome>>;

/// <param name="Problem">What kept the AI from writing the notes (a title list was drafted instead), or the draft from being posted.</param>
public sealed record ReleaseNotesDraftOutcome(
    string FromVersion,
    string ToVersion,
    bool Shown,
    ReleaseNotesAuthor WrittenBy,
    ulong? DraftChannelId,
    ulong? DraftMessageId,
    string? Problem);

public sealed partial class DraftReleaseNotesHandler(
    ReleaseNotesAccess access,
    IBotBuildInfo buildInfo,
    IReleaseAnnouncementRepository announcements,
    IUnitOfWork unitOfWork,
    ReleaseNotesDrafting drafting,
    TimeProvider timeProvider,
    ILogger<DraftReleaseNotesHandler> logger) : IRequestHandler<DraftReleaseNotesCommand, Result<ReleaseNotesDraftOutcome>>
{
    public async Task<Result<ReleaseNotesDraftOutcome>> Handle(DraftReleaseNotesCommand request, CancellationToken cancellationToken)
    {
        var allowed = await access.CheckAsync(request.RequestedByDiscordUserId, cancellationToken).ConfigureAwait(false);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var toTag = string.IsNullOrWhiteSpace(request.ToVersion) ? buildInfo.Version : request.ToVersion.Trim();
        if (string.IsNullOrWhiteSpace(toTag))
        {
            return Error.Validation("release_notes.no_version",
                "This build doesn't know its version (it was built without BOT_VERSION). Name the versions with `from` and `to`.");
        }

        if (ReleaseVersion.Parse(toTag) is not { IsStable: true } to)
        {
            return Error.Validation("release_notes.not_a_release",
                $"`{toTag}` is no release version. Name one like `0.27.0`.");
        }

        ReleaseVersion? fromVersion = null;
        if (!string.IsNullOrWhiteSpace(request.FromVersion))
        {
            fromVersion = ReleaseVersion.Parse(request.FromVersion);
            if (fromVersion is not { IsStable: true })
            {
                return Error.Validation("release_notes.not_a_release",
                    $"`{request.FromVersion.Trim()}` is no release version. Name one like `0.26.0`.");
            }

            if (fromVersion >= to)
            {
                return Error.Validation("release_notes.empty_range", $"`from` must be an older version than `{toTag}`.");
            }
        }

        await ReleaseNotesLock.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await DraftAsync(request, to, toTag, fromVersion is null ? null : request.FromVersion!.Trim(), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            ReleaseNotesLock.Semaphore.Release();
        }
    }

    private async Task<Result<ReleaseNotesDraftOutcome>> DraftAsync(
        DraftReleaseNotesCommand request,
        ReleaseVersion to,
        string toTag,
        string? fromTag,
        CancellationToken cancellationToken)
    {
        var all = await announcements.ReadAllAsync(cancellationToken).ConfigureAwait(false);

        if (fromTag is null)
        {
            fromTag = ReleaseNotesDrafting.LastSettled(all, below: to)?.Tag;
            if (fromTag is null)
            {
                var previous = await drafting.ReadPreviousTagAsync(to, cancellationToken).ConfigureAwait(false);
                if (previous.IsFailure)
                {
                    return previous.Error.Type == ErrorType.NotFound
                        ? previous.Error
                        : Error.Unexpected(previous.Error.Code, $"GitHub could not be read: {previous.Error.Message}");
                }

                fromTag = previous.Value;
            }
        }

        // The admin's draft covers what open drafts up to its version would announce: one draft to decide on.
        var takenOver = all
            .Where(notes => notes.IsOpen && ReleaseVersion.Parse(notes.ToVersion) is { } version && version <= to)
            .ToList();

        var notes = ReleaseAnnouncement.Create(fromTag, toTag, requestedByAdmin: true, timeProvider.GetUtcNow());
        // Asking for a draft while the automatic one keeps failing must not start with the same models again.
        notes.RememberFailedModels(takenOver
            .Where(older => ReleaseVersion.Parse(older.ToVersion) is { } version && version.CompareTo(to) == 0)
            .SelectMany(older => older.FailedModels));
        announcements.Add(notes);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogRequested(logger, request.RequestedByDiscordUserId, fromTag, toTag);

        await drafting.ReplaceAsync(takenOver, toTag, cancellationToken).ConfigureAwait(false);

        var result = await drafting.AdvanceAsync(notes, ReleaseNotesDraftMode.OnDemand, cancellationToken).ConfigureAwait(false);
        return new ReleaseNotesDraftOutcome(
            notes.FromVersion,
            notes.ToVersion,
            result.Shown,
            notes.WrittenBy,
            notes.DraftChannelId,
            notes.DraftMessageId,
            result.Problem);
    }

    [LoggerMessage(LogLevel.Information, "Release notes {From} → {To}: draft requested by {UserId}.")]
    static partial void LogRequested(ILogger logger, ulong userId, string from, string to);
}
