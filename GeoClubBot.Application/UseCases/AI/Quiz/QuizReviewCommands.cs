using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>One quiz question as an admin reviews it (#585).</summary>
/// <param name="Preview">The question as it would be asked; null when its picture is no longer in the index.</param>
/// <param name="Reports">Every report on it, dismissed ones included, oldest first.</param>
/// <param name="Retired">Its retirement; null when it is asked.</param>
/// <param name="Position">Where it is in the queue, from 0.</param>
/// <param name="Count">How many questions the queue holds.</param>
public sealed record QuizReview(
    QuizReviewQueue Queue,
    AiQuizItem Item,
    AiQuizItemQuestion Question,
    AiQuizRound? Preview,
    IReadOnlyList<AiQuizReport> Reports,
    AiQuizRetiredQuestion? Retired,
    int Position,
    int Count);

/// <summary>The question at <paramref name="Skip"/> of an admin's review queue (#585); null when the queue is done.</summary>
public sealed record ReadQuizReviewQuery(QuizReviewQueue Queue, int Skip) : IQuery<Result<QuizReview?>>;

public sealed class ReadQuizReviewHandler(
    IAiQuizItemRepository items,
    IAiQuizReportRepository reports,
    IKnowledgeIndex index,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider)
    : IRequestHandler<ReadQuizReviewQuery, Result<QuizReview?>>
{
    public async Task<Result<QuizReview?>> Handle(ReadQuizReviewQuery request, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;

        // Past the end (the last one was kept), the queue starts over rather than look empty.
        var skip = Math.Max(0, request.Skip);
        var entry = await items.ReadReviewAsync(request.Queue, QuizPictureRater.VersionOf(settings), skip, cancellationToken).ConfigureAwait(false);
        if (entry is null && skip > 0)
        {
            skip = 0;
            entry = await items.ReadReviewAsync(request.Queue, QuizPictureRater.VersionOf(settings), skip, cancellationToken).ConfigureAwait(false);
        }

        if (entry is null)
        {
            return Result<QuizReview?>.Success(null);
        }

        var chunk = (await index.ReadChunksAsync([entry.Item.ChunkId], cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(hit => hit.ImageUrl is not null);
        var preview = chunk is null
            ? null
            : StartQuizRoundHandler.ToRound(chunk, entry.Question, null, new StartQuizRoundCommand(0, 0), settings, timeProvider.GetUtcNow());

        var questionReports = await reports.ReadAsync(entry.Item.ChunkId, entry.Question.Kind, cancellationToken).ConfigureAwait(false);
        var retired = await reports.ReadRetiredAsync(entry.Item.ChunkId, entry.Question.Kind, cancellationToken).ConfigureAwait(false);
        return new QuizReview(request.Queue, entry.Item, entry.Question, preview, questionReports, retired, skip, entry.Count);
    }
}

/// <summary>
/// An admin keeps a quiz question (#585): it leaves the review queue, and the reports on it so far are
/// answered, so they neither list it again nor count towards retiring it.
/// </summary>
public sealed record KeepQuizQuestionCommand(Guid ChunkId, AiQuizQuestionKind Kind, ulong UserId) : ICommand<Result<bool>>;

public sealed class KeepQuizQuestionHandler(IAiQuizItemRepository items, IAiQuizReportRepository reports, TimeProvider timeProvider)
    : IRequestHandler<KeepQuizQuestionCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(KeepQuizQuestionCommand request, CancellationToken cancellationToken)
    {
        var question = await items.ReadQuestionAsync(request.ChunkId, request.Kind, cancellationToken).ConfigureAwait(false);
        if (question is null)
        {
            return Error.NotFound(QuizErrorCodes.RoundNotFound, "That quiz question is gone; it was rated again since.");
        }

        var now = timeProvider.GetUtcNow();
        question.MarkReviewed(request.UserId, now);
        foreach (var report in await reports.ReadAsync(request.ChunkId, request.Kind, cancellationToken).ConfigureAwait(false))
        {
            if (report.DismissedAtUtc is null)
            {
                report.Dismiss(now);
            }
        }

        return true;
    }
}
