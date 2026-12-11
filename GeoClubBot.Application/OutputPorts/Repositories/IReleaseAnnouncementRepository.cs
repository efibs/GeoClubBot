using Entities;

namespace UseCases.OutputPorts.Repositories;

public interface IReleaseAnnouncementRepository
{
    /// <summary>Every release's notes, tracked: one row per release, so there are only ever a few dozen.</summary>
    Task<List<ReleaseAnnouncement>> ReadAllAsync(CancellationToken cancellationToken = default);

    /// <summary>One release's notes, tracked; null when there are none with that id.</summary>
    Task<ReleaseAnnouncement?> ReadByIdAsync(int id, CancellationToken cancellationToken = default);

    void Add(ReleaseAnnouncement announcement);
}
