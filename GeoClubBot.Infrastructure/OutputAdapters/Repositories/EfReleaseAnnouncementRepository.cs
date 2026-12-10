using Entities;
using Infrastructure.OutputAdapters.DataAccess;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.Repositories;

namespace Infrastructure.OutputAdapters.Repositories;

public class EfReleaseAnnouncementRepository(GeoClubBotDbContext dbContext) : IReleaseAnnouncementRepository
{
    public Task<List<ReleaseAnnouncement>> ReadAllAsync(CancellationToken cancellationToken = default) =>
        dbContext.ReleaseAnnouncements
            .OrderBy(notes => notes.Id)
            .ToListAsync(cancellationToken);

    public Task<ReleaseAnnouncement?> ReadByIdAsync(int id, CancellationToken cancellationToken = default) =>
        dbContext.ReleaseAnnouncements.FirstOrDefaultAsync(notes => notes.Id == id, cancellationToken);

    public void Add(ReleaseAnnouncement announcement)
    {
        dbContext.ReleaseAnnouncements.Add(announcement);
    }
}
