using Entities;

namespace UseCases.OutputPorts.Repositories;

/// <summary>How far a member's practice queue (#579) is: questions due now, still coming back, and learnt.</summary>
public sealed record QuizPracticeProgress(int Due, int Learning, int Learnt);

/// <summary>Members' practice queues (#579).</summary>
public interface IAiQuizPracticeRepository
{
    void Add(AiQuizPracticeCard card);

    void Remove(AiQuizPracticeCard card);

    Task<AiQuizPracticeCard?> ReadAsync(ulong userId, Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default);

    /// <summary>The member's questions due by <paramref name="nowUtc"/>, longest due first, of one country or topic when given.</summary>
    Task<IReadOnlyList<AiQuizPracticeCard>> ReadDueAsync(
        ulong userId,
        DateTimeOffset nowUtc,
        string? country,
        AiQuizTopic? topic,
        int max,
        CancellationToken cancellationToken = default);

    /// <summary>Every picture in the member's queue, learnt ones included, so new practice questions are new.</summary>
    Task<IReadOnlySet<Guid>> ReadChunkIdsAsync(ulong userId, CancellationToken cancellationToken = default);

    Task<QuizPracticeProgress> ReadProgressAsync(ulong userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}
