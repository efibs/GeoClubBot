using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Retrieval;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>A practice question (#579) and how far the member's queue is.</summary>
/// <param name="IsReview">Whether it came back from the queue; otherwise it is new to them.</param>
public sealed record QuizPracticeQuestion(AiQuizRound Round, bool IsReview, QuizPracticeProgress Progress);

/// <summary>A practice answer (#579): whether it was right, and when the question comes back.</summary>
/// <param name="Card">The question in the member's queue after the answer; null when it is not (a new question answered right).</param>
public sealed record QuizPracticeOutcome(AiQuizRound Round, int OptionIndex, bool Right, AiQuizPracticeCard? Card);

/// <summary>
/// A private practice question (#579) for one member: a question of their queue that is due first, else a
/// new one they have not met in practice, with the same filters as <c>/ai quiz</c> (the difficulty only
/// for new ones). It scores nothing.
/// </summary>
public sealed record StartQuizPracticeCommand(
    ulong ChannelId,
    ulong UserId,
    string? Country = null,
    bool LesserKnownOnly = false,
    AiQuizDifficulty? Difficulty = null,
    AiQuizTopic? Topic = null) : ICommand<Result<QuizPracticeQuestion>>;

/// <summary>The practising member's answer to their practice question (#579).</summary>
public sealed record AnswerQuizPracticeCommand(Guid RoundId, ulong UserId, int OptionIndex) : ICommand<Result<QuizPracticeOutcome>>;

public static class QuizPracticeErrorCodes
{
    public const string NotYourPractice = "ai.quiz_not_your_practice";
}

public sealed partial class StartQuizPracticeHandler(
    IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>> drawQuestion,
    IAiQuizPracticeRepository practice,
    IAiQuizRoundRepository rounds,
    IAiQuizItemRepository items,
    IAiQuizReportRepository reports,
    IKnowledgeIndex knowledgeIndex,
    IInsetMapDetector insetMaps,
    KnowledgeCountryDirectory countryDirectory,
    IOptions<AiQuizConfiguration> configuration,
    IOptions<AiConfiguration> aiConfiguration,
    TimeProvider timeProvider,
    ILogger<StartQuizPracticeHandler> logger)
    : IRequestHandler<StartQuizPracticeCommand, Result<QuizPracticeQuestion>>
{
    /// <summary>Due questions looked at before a new one is drawn: those whose picture is gone leave the queue.</summary>
    private const int DueLookedAt = 5;

    public async Task<Result<QuizPracticeQuestion>> Handle(StartQuizPracticeCommand request, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;
        if (!aiConfiguration.Value.Active || !settings.Enabled)
        {
            return Error.Validation(QuizErrorCodes.Disabled, "The quiz is turned off.");
        }

        string? countryName = null;
        if (!string.IsNullOrWhiteSpace(request.Country))
        {
            var gazetteer = await countryDirectory.ReadAsync(cancellationToken).ConfigureAwait(false);
            var resolved = StartQuizRoundHandler.ResolveCountry(gazetteer, request.Country);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            countryName = resolved.Value.Name;
        }

        var now = timeProvider.GetUtcNow();
        var progress = await practice.ReadProgressAsync(request.UserId, now, cancellationToken).ConfigureAwait(false);
        var draw = new StartQuizRoundCommand(request.ChannelId, request.UserId, request.Country, request.LesserKnownOnly, request.Difficulty, request.Topic);

        var due = await practice.ReadDueAsync(request.UserId, now, countryName, request.Topic, DueLookedAt, cancellationToken).ConfigureAwait(false);
        foreach (var card in due)
        {
            if (await ReviewOfAsync(card, countryName, draw, settings, now, cancellationToken).ConfigureAwait(false) is { } review)
            {
                review.ForPractice(request.UserId);
                rounds.Add(review);
                return new QuizPracticeQuestion(review, IsReview: true, progress);
            }

            // Its picture is gone from the index or shows the answer on an inset map, or its question was retired: it cannot come back.
            practice.Remove(card);
            LogDropped(logger, card.ChunkId, card.Kind, request.UserId);
        }

        var met = await practice.ReadChunkIdsAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        var drawn = await drawQuestion.Handle(draw with { ExcludedChunkIds = met }, cancellationToken).ConfigureAwait(false);
        if (drawn.IsFailure)
        {
            return drawn.Error;
        }

        drawn.Value.ForPractice(request.UserId);
        return new QuizPracticeQuestion(drawn.Value, IsReview: false, progress);
    }

    private async Task<AiQuizRound?> ReviewOfAsync(
        AiQuizPracticeCard card,
        string? countryName,
        StartQuizRoundCommand draw,
        AiQuizConfiguration settings,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var question = await items.ReadQuestionAsync(card.ChunkId, card.Kind, cancellationToken).ConfigureAwait(false);
        if (question is null || await reports.ReadRetiredAsync(card.ChunkId, card.Kind, cancellationToken).ConfigureAwait(false) is not null)
        {
            return null;
        }

        var hits = await knowledgeIndex.ReadChunksAsync([card.ChunkId], cancellationToken).ConfigureAwait(false);
        return hits.FirstOrDefault(hit => hit.Id == card.ChunkId) is { ImageUrl: { } imageUrl } hit
               && !(QuizRatingPrompt.ToldByAnInsetMap.Contains(card.Kind)
                    && await insetMaps.HasInsetMapAsync(imageUrl, cancellationToken).ConfigureAwait(false))
            ? StartQuizRoundHandler.ToRound(hit, question, countryName, draw, settings, now)
            : null;
    }

    [LoggerMessage(LogLevel.Information, "Quiz practice: {ChunkId} ({Kind}) left {UserId}'s queue, its picture or question being gone.")]
    static partial void LogDropped(ILogger logger, Guid chunkId, AiQuizQuestionKind kind, ulong userId);
}

public sealed class AnswerQuizPracticeHandler(
    IAiQuizRoundRepository rounds,
    IAiQuizPracticeRepository practice,
    TimeProvider timeProvider)
    : IRequestHandler<AnswerQuizPracticeCommand, Result<QuizPracticeOutcome>>
{
    public async Task<Result<QuizPracticeOutcome>> Handle(AnswerQuizPracticeCommand request, CancellationToken cancellationToken)
    {
        var round = await rounds.ReadAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        if (round is null)
        {
            return Error.NotFound(QuizErrorCodes.RoundNotFound, "That practice question is gone; start a new one.");
        }

        if (round.PracticeUserId != request.UserId)
        {
            return Error.Forbidden(QuizPracticeErrorCodes.NotYourPractice, "That is someone else's practice question.");
        }

        if (round.IsRevealed)
        {
            return Error.Conflict(QuizErrorCodes.AlreadyGuessed, "You answered that one already; press **Next** for another.");
        }

        var now = timeProvider.GetUtcNow();
        if (round.AnswerPractice(request.UserId, request.OptionIndex, now) is not { } right)
        {
            return Error.Validation(QuizErrorCodes.RoundNotFound, "That is none of the answers.");
        }

        var card = await QuizPractice.RecordAsync(practice, request.UserId, round, right, now, cancellationToken).ConfigureAwait(false);
        return new QuizPracticeOutcome(round, request.OptionIndex, right, card);
    }
}
