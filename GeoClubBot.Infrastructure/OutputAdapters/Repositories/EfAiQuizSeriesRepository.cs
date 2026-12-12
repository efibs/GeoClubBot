using Entities;
using Infrastructure.OutputAdapters.DataAccess;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.Repositories;

namespace Infrastructure.OutputAdapters.Repositories;

public class EfAiQuizSeriesRepository(GeoClubBotDbContext dbContext) : IAiQuizSeriesRepository
{
    public void Add(AiQuizSeries series) => dbContext.AiQuizSeries.Add(series);

    public Task<AiQuizSeries?> ReadAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AiQuizSeries.FirstOrDefaultAsync(series => series.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AiQuizSeries>> ReadRunningAsync(CancellationToken cancellationToken = default) =>
        await dbContext.AiQuizSeries
            .Where(series => series.EndedAtUtc == null)
            .OrderBy(series => series.StartedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
}
