using Entities;

namespace UseCases.OutputPorts.Repositories;

/// <summary>Members' reports of bad quiz questions, and the questions retired for them (#582).</summary>
public interface IAiQuizReportRepository
{
    void Add(AiQuizReport report);

    /// <summary>Every report of a picture's question of one kind, tracked for changes.</summary>
    Task<IReadOnlyList<AiQuizReport>> ReadAsync(Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default);

    /// <summary>The question's retirement, tracked; null while it is asked.</summary>
    Task<AiQuizRetiredQuestion?> ReadRetiredAsync(Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default);

    /// <summary>Of these pictures, the questions retired, by picture.</summary>
    Task<IReadOnlyCollection<(Guid ChunkId, AiQuizQuestionKind Kind)>> ReadRetiredAsync(
        IReadOnlyCollection<Guid> chunkIds,
        CancellationToken cancellationToken = default);

    void Retire(AiQuizRetiredQuestion retired);

    void Reinstate(AiQuizRetiredQuestion retired);
}
