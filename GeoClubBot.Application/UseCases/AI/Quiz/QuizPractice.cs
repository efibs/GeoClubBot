using Entities;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>How an answer moves a member's practice queue (#579), wherever it was given.</summary>
public static class QuizPractice
{
    /// <summary>
    /// A question answered: a miss joins the queue or starts again at a day; a right answer moves a question
    /// already queued on a step, once it is due (answered sooner, it keeps its wait).
    /// </summary>
    /// <returns>The member's card for the question after the answer; null when it is not in the queue.</returns>
    public static async Task<AiQuizPracticeCard?> RecordAsync(
        IAiQuizPracticeRepository practice,
        ulong userId,
        AiQuizRound round,
        bool right,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(practice);
        ArgumentNullException.ThrowIfNull(round);

        // A "which one" question (#580) is put together when asked, so it cannot be asked again as it was.
        if (round.Kind == AiQuizQuestionKind.WhichOne)
        {
            return null;
        }

        var card = await practice.ReadAsync(userId, round.ChunkId, round.Kind, cancellationToken).ConfigureAwait(false);
        if (card is null)
        {
            if (right)
            {
                return null;
            }

            card = AiQuizPracticeCard.Missed(userId, round.ChunkId, round.Kind, round.QuestionCountry, nowUtc);
            practice.Add(card);
            return card;
        }

        if (!right || card.DueAtUtc <= nowUtc)
        {
            card.Answered(right, nowUtc);
        }

        return card;
    }
}
