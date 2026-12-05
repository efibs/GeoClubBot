using Entities;
using UseCases.OutputPorts.Projections;

namespace UseCases.OutputPorts.Repositories;

public interface IHistoryRepository
{
    List<ClubMemberHistoryEntry> CreateHistoryEntries(ICollection<ClubMemberHistoryEntry> entries);

    /// <summary>The player's history entries in that club, in no particular order.</summary>
    Task<List<ClubMemberHistoryEntry>> ReadHistoryEntriesByUserIdAsync(string userId, Guid clubId, CancellationToken cancellationToken = default);

    Task<List<LatestHistoryEntryProjection>> ReadLatestHistoryEntryProjectionsByClubIdAsync(Guid clubId, CancellationToken cancellationToken = default);

    Task<List<ClubMemberHistoryEntry>> ReadHistoryEntriesByClubIdAsync(Guid clubId, CancellationToken cancellationToken = default);

    /// <summary>The club's history entries of its current members, each with the member's nickname and join time.</summary>
    Task<List<HistoryEntryProjection>> ReadHistoryEntryProjectionsByClubIdAsync(Guid clubId, CancellationToken cancellationToken = default);

    Task<int> DeleteHistoryEntriesBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken = default);
}
