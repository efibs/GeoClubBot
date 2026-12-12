using Entities;
using UseCases.OutputPorts.Repositories;

namespace UseCases.OutputPorts.Discord;

/// <summary>The quiz's posted questions, as the reveal job reaches them without an interaction (#491).</summary>
public interface IAiQuizMessages
{
    /// <summary>Edits a round's message to show the answer, the explanation and how everyone did; false when it could not.</summary>
    Task<bool> ShowAnswerAsync(AiQuizRound round, CancellationToken cancellationToken = default);

    /// <summary>Posts a member's report of a question to the admins' channel (#582); false when it could not.</summary>
    Task<bool> PostReportAsync(QuizReportNotice notice, CancellationToken cancellationToken = default);

    /// <summary>Posts a series question (#576) in its channel with its picture; the message's id, or null when it could not.</summary>
    Task<ulong?> PostRoundAsync(AiQuizRound round, CancellationToken cancellationToken = default);

    /// <summary>Posts a series' scoreboard in its channel when it ends (#576); false when it could not.</summary>
    Task<bool> PostSeriesEndAsync(QuizSeriesScoreboard scoreboard, CancellationToken cancellationToken = default);
}

/// <param name="Series">The series, ended.</param>
/// <param name="Asked">The questions posted before it ended.</param>
/// <param name="Lines">Every member who answered, best first: most points, then most right.</param>
public sealed record QuizSeriesScoreboard(AiQuizSeries Series, int Asked, IReadOnlyList<QuizScoreLine> Lines)
{
    /// <summary>The scoreboard of a series from its rounds: the posted ones count, queued ones were never seen.</summary>
    public static QuizSeriesScoreboard Of(AiQuizSeries series, IEnumerable<AiQuizRound> rounds)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(rounds);

        var asked = rounds.Where(round => !round.IsQueued).ToList();
        var lines = asked
            .SelectMany(round => round.Guesses)
            .GroupBy(guess => guess.UserId)
            .Select(group => new QuizScoreLine(group.Key, group.Sum(guess => guess.Points), group.Count(guess => guess.Correct), group.Count()))
            .OrderByDescending(line => line.Points)
            .ThenByDescending(line => line.Right)
            .ThenBy(line => line.UserId)
            .ToList();
        return new QuizSeriesScoreboard(series, asked.Count, lines);
    }
}

/// <param name="Round">The round it was reported from.</param>
/// <param name="Report">The new report.</param>
/// <param name="Reports">Every report of the question that still counts, this one included.</param>
/// <param name="Retired">Whether the question is retired now.</param>
/// <param name="ChannelId">The admins' channel.</param>
public sealed record QuizReportNotice(AiQuizRound Round, AiQuizReport Report, int Reports, bool Retired, ulong ChannelId);
