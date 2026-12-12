using Entities;
using Infrastructure.OutputAdapters.DataAccess;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.Repositories;

namespace Infrastructure.OutputAdapters.Repositories;

public class EfAiQuizReportRepository(GeoClubBotDbContext dbContext) : IAiQuizReportRepository
{
    public void Add(AiQuizReport report) => dbContext.AiQuizReports.Add(report);

    public async Task<IReadOnlyList<AiQuizReport>> ReadAsync(Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default) =>
        await dbContext.AiQuizReports
            .Where(report => report.ChunkId == chunkId && report.Kind == kind)
            .OrderBy(report => report.ReportedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<AiQuizRetiredQuestion?> ReadRetiredAsync(Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default) =>
        dbContext.AiQuizRetiredQuestions.FirstOrDefaultAsync(retired => retired.ChunkId == chunkId && retired.Kind == kind, cancellationToken);

    public async Task<IReadOnlyCollection<(Guid ChunkId, AiQuizQuestionKind Kind)>> ReadRetiredAsync(
        IReadOnlyCollection<Guid> chunkIds,
        CancellationToken cancellationToken = default)
    {
        if (chunkIds.Count == 0)
        {
            return [];
        }

        var ids = chunkIds.ToList();
        var retired = await dbContext.AiQuizRetiredQuestions
            .AsNoTracking()
            .Where(question => ids.Contains(question.ChunkId))
            .Select(question => new { question.ChunkId, question.Kind })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. retired.Select(question => (question.ChunkId, question.Kind))];
    }

    public void Retire(AiQuizRetiredQuestion retired) => dbContext.AiQuizRetiredQuestions.Add(retired);

    public void Reinstate(AiQuizRetiredQuestion retired) => dbContext.AiQuizRetiredQuestions.Remove(retired);
}
