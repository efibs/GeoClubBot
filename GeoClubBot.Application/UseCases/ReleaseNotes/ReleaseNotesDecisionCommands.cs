using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>Posts a draft's notes for members (#573), pinging the configured role.</summary>
public sealed record PublishReleaseNotesCommand(int ReleaseNotesId, ulong DiscordUserId) : ICommand<Result<ReleaseNotesPublished>>;

public sealed record ReleaseNotesPublished(ulong ChannelId, ulong MessageId);

/// <summary>Throws a draft away; its versions count as announced (#573).</summary>
public sealed record DiscardReleaseNotesCommand(int ReleaseNotesId, ulong DiscordUserId) : ICommand<Result>;

/// <summary>Replaces a draft's text with an admin's (#573).</summary>
public sealed record EditReleaseNotesCommand(int ReleaseNotesId, ulong DiscordUserId, string Text) : ICommand<Result>;

/// <summary>Has the AI write a draft again (#573); the draft keeps its text when it cannot.</summary>
public sealed record RegenerateReleaseNotesCommand(int ReleaseNotesId, ulong DiscordUserId) : ICommand<Result<ReleaseNotesDraftResult>>;

/// <summary>A draft's text, for the Edit form (#573).</summary>
public sealed record ReadReleaseNotesTextQuery(int ReleaseNotesId, ulong DiscordUserId) : IQuery<Result<string>>;

/// <summary>What an admin is asked about before a draft's text is lost (#657).</summary>
public sealed record ReadReleaseNotesDraftQuery(int ReleaseNotesId, ulong DiscordUserId) : IQuery<Result<ReleaseNotesDraftInfo>>;

/// <param name="WrittenByAdmin">Whether the text is an admin's own, which nobody could write again.</param>
public sealed record ReleaseNotesDraftInfo(string FromVersion, string ToVersion, bool WrittenByAdmin);

/// <summary>Loads a draft an admin acts on, refusing anyone else and notes already decided on.</summary>
internal static class ReleaseNotesDecision
{
    public static async Task<Result<ReleaseAnnouncement>> ReadDraftAsync(
        ReleaseNotesAccess access,
        IReleaseAnnouncementRepository announcements,
        int id,
        ulong discordUserId,
        CancellationToken cancellationToken)
    {
        var allowed = await access.CheckAsync(discordUserId, cancellationToken).ConfigureAwait(false);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var notes = await announcements.ReadByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (notes is null)
        {
            return Error.NotFound("release_notes.not_found", "These release notes no longer exist.");
        }

        return notes.Status switch
        {
            ReleaseAnnouncementStatus.Drafted => notes,
            ReleaseAnnouncementStatus.Published => Error.Conflict("release_notes.decided", "These release notes were already published."),
            ReleaseAnnouncementStatus.Discarded => Error.Conflict("release_notes.decided", "These release notes were discarded."),
            ReleaseAnnouncementStatus.Replaced => Error.Conflict("release_notes.decided",
                $"These release notes were replaced by those for {notes.ReplacedByVersion}."),
            _ => Error.Conflict("release_notes.not_drafted", "These release notes have no text yet.")
        };
    }
}

public sealed partial class PublishReleaseNotesHandler(
    ReleaseNotesAccess access,
    IReleaseAnnouncementRepository announcements,
    IReleaseNotesMessages messages,
    IUnitOfWork unitOfWork,
    IOptions<ReleaseNotesConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<PublishReleaseNotesHandler> logger) : IRequestHandler<PublishReleaseNotesCommand, Result<ReleaseNotesPublished>>
{
    public async Task<Result<ReleaseNotesPublished>> Handle(PublishReleaseNotesCommand request, CancellationToken cancellationToken)
    {
        await ReleaseNotesLock.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var draft = await ReleaseNotesDecision
                .ReadDraftAsync(access, announcements, request.ReleaseNotesId, request.DiscordUserId, cancellationToken)
                .ConfigureAwait(false);
            if (draft.IsFailure)
            {
                return draft.Error;
            }

            var notes = draft.Value;
            if (configuration.Value.ChannelId is not { } channelId
                || await messages.PublishAsync(notes, cancellationToken).ConfigureAwait(false) is not { } messageId)
            {
                return Error.Unexpected("release_notes.publish_failed",
                    "The notes could not be posted in the release notes channel. Check that I can post there.");
            }

            notes.Publish(channelId, messageId, request.DiscordUserId, timeProvider.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            LogPublished(logger, notes.FromVersion, notes.ToVersion, request.DiscordUserId);

            await messages.UpdateDraftAsync(notes, cancellationToken).ConfigureAwait(false);
            return new ReleaseNotesPublished(channelId, messageId);
        }
        finally
        {
            ReleaseNotesLock.Semaphore.Release();
        }
    }

    [LoggerMessage(LogLevel.Information, "Release notes {From} → {To}: published by {UserId}.")]
    static partial void LogPublished(ILogger logger, string from, string to, ulong userId);
}

public sealed partial class DiscardReleaseNotesHandler(
    ReleaseNotesAccess access,
    IReleaseAnnouncementRepository announcements,
    IReleaseNotesMessages messages,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<DiscardReleaseNotesHandler> logger) : IRequestHandler<DiscardReleaseNotesCommand, Result>
{
    public async Task<Result> Handle(DiscardReleaseNotesCommand request, CancellationToken cancellationToken)
    {
        await ReleaseNotesLock.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var draft = await ReleaseNotesDecision
                .ReadDraftAsync(access, announcements, request.ReleaseNotesId, request.DiscordUserId, cancellationToken)
                .ConfigureAwait(false);
            if (draft.IsFailure)
            {
                return draft.Error;
            }

            var notes = draft.Value;
            notes.Discard(request.DiscordUserId, timeProvider.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            LogDiscarded(logger, notes.FromVersion, notes.ToVersion, request.DiscordUserId);

            await messages.UpdateDraftAsync(notes, cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        finally
        {
            ReleaseNotesLock.Semaphore.Release();
        }
    }

    [LoggerMessage(LogLevel.Information, "Release notes {From} → {To}: discarded by {UserId}.")]
    static partial void LogDiscarded(ILogger logger, string from, string to, ulong userId);
}

public sealed class EditReleaseNotesHandler(
    ReleaseNotesAccess access,
    IReleaseAnnouncementRepository announcements,
    ReleaseNotesDrafting drafting,
    IUnitOfWork unitOfWork) : IRequestHandler<EditReleaseNotesCommand, Result>
{
    public async Task<Result> Handle(EditReleaseNotesCommand request, CancellationToken cancellationToken)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return Error.Validation("release_notes.empty", "The notes must not be empty. Use Discard to throw them away.");
        }

        if (text.Length > ReleaseNotesText.MaxLength)
        {
            return Error.Validation("release_notes.too_long", $"The notes must fit {ReleaseNotesText.MaxLength} characters.");
        }

        await ReleaseNotesLock.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var draft = await ReleaseNotesDecision
                .ReadDraftAsync(access, announcements, request.ReleaseNotesId, request.DiscordUserId, cancellationToken)
                .ConfigureAwait(false);
            if (draft.IsFailure)
            {
                return draft.Error;
            }

            draft.Value.Edit(text, request.DiscordUserId);
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await drafting.ShowDraftAsync(draft.Value, cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        finally
        {
            ReleaseNotesLock.Semaphore.Release();
        }
    }
}

public sealed class RegenerateReleaseNotesHandler(
    ReleaseNotesAccess access,
    IReleaseAnnouncementRepository announcements,
    ReleaseNotesDrafting drafting) : IRequestHandler<RegenerateReleaseNotesCommand, Result<ReleaseNotesDraftResult>>
{
    public async Task<Result<ReleaseNotesDraftResult>> Handle(RegenerateReleaseNotesCommand request, CancellationToken cancellationToken)
    {
        await ReleaseNotesLock.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var draft = await ReleaseNotesDecision
                .ReadDraftAsync(access, announcements, request.ReleaseNotesId, request.DiscordUserId, cancellationToken)
                .ConfigureAwait(false);
            if (draft.IsFailure)
            {
                return draft.Error;
            }

            return await drafting.AdvanceAsync(draft.Value, ReleaseNotesDraftMode.Regenerate, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseNotesLock.Semaphore.Release();
        }
    }
}

public sealed class ReadReleaseNotesTextHandler(
    ReleaseNotesAccess access,
    IReleaseAnnouncementRepository announcements) : IRequestHandler<ReadReleaseNotesTextQuery, Result<string>>,
      IRequestHandler<ReadReleaseNotesDraftQuery, Result<ReleaseNotesDraftInfo>>
{
    public async Task<Result<ReleaseNotesDraftInfo>> Handle(ReadReleaseNotesDraftQuery request, CancellationToken cancellationToken)
    {
        var draft = await ReleaseNotesDecision
            .ReadDraftAsync(access, announcements, request.ReleaseNotesId, request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);

        return draft.IsFailure
            ? draft.Error
            : new ReleaseNotesDraftInfo(
                draft.Value.FromVersion, draft.Value.ToVersion, draft.Value.WrittenBy == ReleaseNotesAuthor.Admin);
    }

    public async Task<Result<string>> Handle(ReadReleaseNotesTextQuery request, CancellationToken cancellationToken)
    {
        var draft = await ReleaseNotesDecision
            .ReadDraftAsync(access, announcements, request.ReleaseNotesId, request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);

        return draft.IsFailure ? draft.Error : draft.Value.Text ?? string.Empty;
    }
}
