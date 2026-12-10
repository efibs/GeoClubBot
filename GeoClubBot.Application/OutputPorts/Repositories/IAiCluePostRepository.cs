using Entities;

namespace UseCases.OutputPorts.Repositories;

public interface IAiCluePostRepository
{
    /// <summary>The chunks posted as a clue of the day, or turned down by its check, since <paramref name="sinceUtc"/>: not drawn again yet.</summary>
    Task<HashSet<Guid>> ReadChunkIdsPostedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default);

    void Add(AiCluePost post);

    /// <summary>The latest posts, newest first, for the admin's overview.</summary>
    Task<IReadOnlyList<AiCluePost>> ReadLatestAsync(int count, CancellationToken cancellationToken = default);
}
