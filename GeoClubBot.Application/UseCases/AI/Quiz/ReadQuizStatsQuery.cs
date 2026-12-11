using MediatR;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>
/// A member's quiz stats (#586): <paramref name="UserId"/>'s, read by <paramref name="RequesterId"/>. Only a
/// quiz admin may read someone else's.
/// </summary>
public sealed record ReadQuizStatsQuery(ulong UserId, ulong RequesterId, bool IsAdmin) : IQuery<Result<QuizStats>>;

public sealed class ReadQuizStatsHandler(IAiQuizRoundRepository rounds) : IRequestHandler<ReadQuizStatsQuery, Result<QuizStats>>
{
    public async Task<Result<QuizStats>> Handle(ReadQuizStatsQuery request, CancellationToken cancellationToken)
    {
        if (request.UserId != request.RequesterId && !request.IsAdmin)
        {
            return Error.Forbidden(QuizErrorCodes.NotYourStats, "Only admins can read another member's quiz stats.");
        }

        var answers = await rounds.ReadAnswersAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        return QuizStats.Of(request.UserId, answers);
    }
}
