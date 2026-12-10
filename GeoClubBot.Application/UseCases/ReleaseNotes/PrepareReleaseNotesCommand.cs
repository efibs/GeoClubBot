using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Releases;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>
/// Drafts the release notes for the running version when it has none yet, and retries what failed (#573).
/// Runs after start-up and on <see cref="ReleaseNotesConfiguration.Schedule"/>; however often it runs, a
/// version gets one draft.
/// </summary>
public sealed record PrepareReleaseNotesCommand : ICommand;

public sealed partial class PrepareReleaseNotesHandler(
    IBotBuildInfo buildInfo,
    IReleaseAnnouncementRepository announcements,
    IUnitOfWork unitOfWork,
    ReleaseNotesDrafting drafting,
    IOptions<ReleaseNotesConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<PrepareReleaseNotesHandler> logger) : IRequestHandler<PrepareReleaseNotesCommand, Unit>
{
    public async Task<Unit> Handle(PrepareReleaseNotesCommand request, CancellationToken cancellationToken)
    {
        if (!configuration.Value.Enabled)
        {
            return Unit.Value;
        }

        // Pre-releases and dev images are never announced; their changes go into the next stable version's notes.
        var runningTag = buildInfo.Version;
        if (ReleaseVersion.Parse(runningTag) is not { IsStable: true } running)
        {
            LogNotARelease(logger, string.IsNullOrWhiteSpace(runningTag) ? "none" : runningTag);
            return Unit.Value;
        }

        await ReleaseNotesLock.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PrepareAsync(running, runningTag!, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseNotesLock.Semaphore.Release();
        }

        return Unit.Value;
    }

    private async Task PrepareAsync(ReleaseVersion running, string runningTag, CancellationToken cancellationToken)
    {
        var all = await announcements.ReadAllAsync(cancellationToken).ConfigureAwait(false);

        var settled = ReleaseNotesDrafting.LastSettled(all);
        if (settled is { } last && last.Version >= running)
        {
            return;
        }

        var open = all.Where(notes => notes.IsOpen).ToList();
        var current = open
            .Where(notes => ReleaseVersion.Parse(notes.ToVersion) is { } version && version.CompareTo(running) == 0)
            .MaxBy(notes => notes.CreatedAt);

        if (current is null)
        {
            // Open notes of older versions are taken over: the new draft starts where they started.
            var older = open
                .Where(notes => ReleaseVersion.Parse(notes.ToVersion) is { } version && version < running)
                .ToList();

            var from = settled?.Tag ?? OldestStart(older);
            if (from is null)
            {
                var previous = await drafting.ReadPreviousTagAsync(running, cancellationToken).ConfigureAwait(false);
                if (previous.IsFailure)
                {
                    LogNoStart(logger, runningTag, previous.Error.Message);
                    return;
                }

                from = previous.Value;
            }

            current = ReleaseAnnouncement.Create(from, runningTag, requestedByAdmin: false, timeProvider.GetUtcNow());
            announcements.Add(current);
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            LogStarted(logger, from, runningTag);

            await drafting.ReplaceAsync(older, runningTag, cancellationToken).ConfigureAwait(false);
        }
        else if (current is { Status: ReleaseAnnouncementStatus.Drafted, DraftMessageId: not null })
        {
            // Waiting for an admin.
            return;
        }

        await drafting.AdvanceAsync(current, ReleaseNotesDraftMode.Scheduled, cancellationToken).ConfigureAwait(false);
    }

    private static string? OldestStart(IEnumerable<ReleaseAnnouncement> older) =>
        older
            .Select(notes => (Version: ReleaseVersion.Parse(notes.FromVersion), notes.FromVersion))
            .Where(start => start.Version is not null)
            .OrderBy(start => start.Version)
            .Select(start => start.FromVersion)
            .FirstOrDefault();

    [LoggerMessage(LogLevel.Debug, "Release notes: the running build ({Version}) is no stable release; nothing to announce.")]
    static partial void LogNotARelease(ILogger logger, string version);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: could not tell which release came before it: {Reason}")]
    static partial void LogNoStart(ILogger logger, string version, string reason);

    [LoggerMessage(LogLevel.Information, "Release notes {From} → {To}: started.")]
    static partial void LogStarted(ILogger logger, string from, string to);
}
