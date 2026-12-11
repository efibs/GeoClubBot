using Entities;

namespace UseCases.OutputPorts.Repositories;

/// <summary>The quiz's series of questions (#576).</summary>
public interface IAiQuizSeriesRepository
{
    void Add(AiQuizSeries series);

    /// <summary>A series, tracked; null when there is none.</summary>
    Task<AiQuizSeries?> ReadAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Every series still running, tracked; oldest first.</summary>
    Task<IReadOnlyList<AiQuizSeries>> ReadRunningAsync(CancellationToken cancellationToken = default);
}
