using Entities;

namespace UseCases.OutputPorts.Discord;

/// <summary>The quiz's posted questions, as the reveal job reaches them without an interaction (#491).</summary>
public interface IAiQuizMessages
{
    /// <summary>Edits a round's message to show the answer, the explanation and how everyone did; false when it could not.</summary>
    Task<bool> ShowAnswerAsync(AiQuizRound round, CancellationToken cancellationToken = default);

    /// <summary>Posts a member's report of a question to the admins' channel (#582); false when it could not.</summary>
    Task<bool> PostReportAsync(QuizReportNotice notice, CancellationToken cancellationToken = default);
}

/// <param name="Round">The round it was reported from.</param>
/// <param name="Report">The new report.</param>
/// <param name="Reports">Every report of the question that still counts, this one included.</param>
/// <param name="Retired">Whether the question is retired now.</param>
/// <param name="ChannelId">The admins' channel.</param>
public sealed record QuizReportNotice(AiQuizRound Round, AiQuizReport Report, int Reports, bool Retired, ulong ChannelId);
