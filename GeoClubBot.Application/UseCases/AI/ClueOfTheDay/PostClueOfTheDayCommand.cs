using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Retrieval;
using Utilities;

namespace UseCases.UseCases.AI.ClueOfTheDay;

/// <summary>
/// Posts one lesser-known clue with its picture to the configured channel.
/// </summary>
/// <param name="ChannelId">A channel to post to instead of the configured one, for an admin trying it out; null posts to the configured one.</param>
public sealed record PostClueOfTheDayCommand(ulong? ChannelId = null) : ICommand<Result<CluePosted>>;

/// <param name="MessageId">The message posted.</param>
/// <param name="Title">What the clue was headed: its guide and section.</param>
/// <param name="SourceUrl">The guide it came from.</param>
public sealed record CluePosted(ulong MessageId, string Title, string SourceUrl);

public static class ClueOfTheDayErrorCodes
{
    public const string Disabled = "ai.clue_of_the_day_disabled";
    public const string NoChannel = "ai.clue_of_the_day_no_channel";
    public const string NothingToPost = "ai.clue_of_the_day_nothing_to_post";
    public const string NotPosted = "ai.clue_of_the_day_not_posted";
    public const string AllRejected = "ai.clue_of_the_day_all_rejected";
}

/// <summary>
/// Draws picture clues the way a question for "a clue I don't know yet" does (<see cref="ClueSampler"/>:
/// random picture chunks of the guides other than PlonkIt, with words of their own, one per guide),
/// leaves out those posted (or turned down) within <see cref="AiClueOfTheDayConfiguration.NoRepeatDays"/>,
/// and posts one like an answer: the heading, the guide's words, the picture uploaded, the guide cited
/// beneath. The post is recorded whether or not the message went out, so a failed post does not make
/// the same clue the next day's. The other pictures the guide shows with the same words are posted with it
/// (<see cref="ClueCompanions"/>, #606) and recorded too, or the same words would come back with the next one.
///
/// With <see cref="AiClueOfTheDayCheckConfiguration.Enabled"/>, a free vision model looks at the
/// candidates one by one first (#555, <see cref="ClueOfTheDayCheck"/>), at most
/// <see cref="AiClueOfTheDayCheckConfiguration.MaxCandidates"/>: the first it approves is posted with its
/// explanation, and those it turns down are recorded so they are not looked at again soon. When no look
/// could be had (no free vision model, the allowance spent, failed requests), a candidate not turned down
/// is posted unchecked, as before the check; when every candidate looked at was turned down, nothing is.
/// </summary>
public sealed partial class PostClueOfTheDayHandler(
    ClueSampler clueSampler,
    IKnowledgeIndex knowledgeIndex,
    ClueOfTheDayCheck check,
    IAiCluePostRepository posts,
    IAiChannelPublisher publisher,
    IOptions<AiClueOfTheDayConfiguration> configuration,
    IOptions<AiConfiguration> aiConfiguration,
    TimeProvider timeProvider,
    ILogger<PostClueOfTheDayHandler> logger)
    : IRequestHandler<PostClueOfTheDayCommand, Result<CluePosted>>
{
    /// <summary>Longest text posted of a clue; a slide's notes can run to pages.</summary>
    public const int MaxClueCharacters = 900;

    /// <summary>Chunks of the clue's guide read to find its other pictures; more than the longest guide holds.</summary>
    private const int MaxGuideChunksRead = 5_000;

    public async Task<Result<CluePosted>> Handle(PostClueOfTheDayCommand request, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;
        if (!aiConfiguration.Value.Active)
        {
            return Error.Validation(ClueOfTheDayErrorCodes.Disabled, "The AI features are off (AI:Active).");
        }

        // An admin's own channel works while the schedule is off; the schedule needs the setting on.
        if (request.ChannelId is null && !settings.Enabled)
        {
            return Error.Validation(ClueOfTheDayErrorCodes.Disabled, "The clue of the day is turned off (AI:ClueOfTheDay:Enabled).");
        }

        var channelId = request.ChannelId ?? settings.TextChannelId;
        if (channelId is null)
        {
            return Error.Validation(ClueOfTheDayErrorCodes.NoChannel, "No channel is configured for the clue of the day (AI:ClueOfTheDay:TextChannelId).");
        }

        var now = timeProvider.GetUtcNow();
        var recent = await posts.ReadChunkIdsPostedSinceAsync(now - TimeSpan.FromDays(settings.NoRepeatDays), cancellationToken)
            .ConfigureAwait(false);

        var drawn = await clueSampler.DrawAsync(Math.Max(1, settings.Draws), settings.ExcludeMainGuideClues, cancellationToken)
            .ConfigureAwait(false);

        var candidates = drawn.Where(hit => !hit.ChunkIds.Any(recent.Contains)).ToList();
        if (candidates.Count == 0)
        {
            LogNothingToPost(logger, drawn.Count, recent.Count);
            return Error.NotFound(ClueOfTheDayErrorCodes.NothingToPost,
                drawn.Count == 0
                    ? "No picture clue could be drawn from the index."
                    : $"Every clue drawn was posted within the last {settings.NoRepeatDays} days; try again, or lower AI:ClueOfTheDay:NoRepeatDays.");
        }

        var choice = settings.Check.Enabled
            ? await ChooseCheckedAsync(candidates, channelId.Value, settings.Check.MaxCandidates, now, cancellationToken).ConfigureAwait(false)
            : new Choice(candidates[0], null, null, 0);
        if (choice.Clue is null)
        {
            LogAllRejected(logger, choice.Rejected);
            return Error.NotFound(ClueOfTheDayErrorCodes.AllRejected,
                $"The {choice.Rejected} clue(s) looked at were all turned down as no clue; try again for another draw.");
        }

        var clue = await WithCompanionsAsync(choice.Clue, cancellationToken).ConfigureAwait(false);
        var answer = ClueOfTheDayPost.Build(
            clue, settings.Heading, MaxClueCharacters, choice.Explanation, choice.Model, aiConfiguration.Value.MaxImagesInReply);

        var messageId = await publisher.PostAsync(channelId.Value, answer, cancellationToken).ConfigureAwait(false);

        foreach (var chunkId in clue.ChunkIds)
        {
            posts.Add(AiCluePost.Create(chunkId, clue.SourceUrl, channelId.Value, messageId, now));
        }

        if (messageId is null)
        {
            LogNotPosted(logger, channelId.Value, clue.SourceUrl);
            return Error.Unexpected(ClueOfTheDayErrorCodes.NotPosted, "The clue could not be posted to the channel; it is not offered again for a while.");
        }

        LogPosted(logger, channelId.Value, clue.SourceUrl);
        return new CluePosted(messageId.Value, answer.Images.Count > 0 ? answer.Images[0].Title ?? string.Empty : string.Empty, clue.SourceUrl);
    }

    /// <summary>The clue with the other pictures its guide shows with the same words; as it was when they cannot be read.</summary>
    private async Task<KnowledgeHit> WithCompanionsAsync(KnowledgeHit clue, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clue.SourceType) || string.IsNullOrWhiteSpace(clue.SourceKey))
        {
            return clue;
        }

        try
        {
            var chunks = await knowledgeIndex
                .ReadSourceChunksAsync(clue.SourceType, clue.SourceKey, MaxGuideChunksRead, cancellationToken)
                .ConfigureAwait(false);
            return ClueCompanions.Join(clue, chunks ?? []);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCompanionsUnread(logger, clue.SourceUrl, exception);
            return clue;
        }
    }

    /// <summary>
    /// The first candidate the vision model approves, with its explanation. Those turned down are
    /// recorded. Without any verdict to go by, the first candidate not turned down, unchecked.
    /// </summary>
    private async Task<Choice> ChooseCheckedAsync(
        IReadOnlyList<KnowledgeHit> candidates,
        ulong channelId,
        int maxCandidates,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var rejected = new HashSet<Guid>();
        var looked = 0;
        var withoutVerdict = false;
        foreach (var candidate in candidates)
        {
            if (looked >= Math.Max(1, maxCandidates))
            {
                break;
            }

            var outcome = await check.CheckAsync(candidate, cancellationToken).ConfigureAwait(false);
            if (outcome.Kind == ClueCheckOutcomeKind.Unavailable)
            {
                withoutVerdict = true;
                break;
            }

            looked++;
            switch (outcome.Kind)
            {
                case ClueCheckOutcomeKind.Approved:
                    return new Choice(candidate, outcome.Explanation, outcome.Model, rejected.Count);
                case ClueCheckOutcomeKind.Rejected:
                    rejected.Add(candidate.Id);
                    posts.Add(AiCluePost.Rejected(candidate.Id, candidate.SourceUrl, channelId, outcome.Reason ?? string.Empty, now));
                    break;
                default:
                    withoutVerdict = true;
                    break;
            }
        }

        if (!withoutVerdict)
        {
            return new Choice(null, null, null, rejected.Count);
        }

        var fallback = candidates.FirstOrDefault(candidate => !rejected.Contains(candidate.Id));
        if (fallback is not null)
        {
            LogPostedUnchecked(logger, fallback.SourceUrl);
        }

        return new Choice(fallback, null, null, rejected.Count);
    }

    /// <param name="Clue">The clue to post; null when every candidate looked at was turned down.</param>
    /// <param name="Explanation">The vision check's explanation; null for a clue posted unchecked.</param>
    private sealed record Choice(KnowledgeHit? Clue, string? Explanation, string? Model, int Rejected);

    [LoggerMessage(LogLevel.Information, "Posted the clue of the day to channel {ChannelId}: {SourceUrl}")]
    static partial void LogPosted(ILogger logger, ulong channelId, string sourceUrl);

    [LoggerMessage(LogLevel.Warning, "The clue of the day could not be posted to channel {ChannelId} ({SourceUrl}); it is recorded so it is not drawn again soon.")]
    static partial void LogNotPosted(ILogger logger, ulong channelId, string sourceUrl);

    [LoggerMessage(LogLevel.Warning, "The other pictures of the clue from {SourceUrl} could not be read; posting it with its own alone.")]
    static partial void LogCompanionsUnread(ILogger logger, string sourceUrl, Exception exception);

    [LoggerMessage(LogLevel.Warning, "No clue of the day to post: all {Rejected} looked at were turned down by the vision check.")]
    static partial void LogAllRejected(ILogger logger, int rejected);

    [LoggerMessage(LogLevel.Warning, "The clue of the day could not be checked by a vision model; posting {SourceUrl} unchecked.")]
    static partial void LogPostedUnchecked(ILogger logger, string sourceUrl);

    [LoggerMessage(LogLevel.Warning, "No clue of the day to post: {Drawn} drawn, {Recent} posted recently.")]
    static partial void LogNothingToPost(ILogger logger, int drawn, int recent);
}
