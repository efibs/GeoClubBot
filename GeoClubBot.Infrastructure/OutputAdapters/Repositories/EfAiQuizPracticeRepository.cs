using Entities;
using Infrastructure.OutputAdapters.DataAccess;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.Repositories;

namespace Infrastructure.OutputAdapters.Repositories;

public class EfAiQuizPracticeRepository(GeoClubBotDbContext dbContext) : IAiQuizPracticeRepository
{
    public void Add(AiQuizPracticeCard card) => dbContext.AiQuizPracticeCards.Add(card);

    public void Remove(AiQuizPracticeCard card) => dbContext.AiQuizPracticeCards.Remove(card);

    public Task<AiQuizPracticeCard?> ReadAsync(ulong userId, Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default) =>
        dbContext.AiQuizPracticeCards.FirstOrDefaultAsync(card => card.UserId == userId && card.ChunkId == chunkId && card.Kind == kind, cancellationToken);

    public async Task<IReadOnlyList<AiQuizPracticeCard>> ReadDueAsync(
        ulong userId,
        DateTimeOffset nowUtc,
        string? country,
        AiQuizTopic? topic,
        int max,
        CancellationToken cancellationToken = default)
    {
        var due = dbContext.AiQuizPracticeCards
            .Where(card => card.UserId == userId && card.LearntAtUtc == null && card.DueAtUtc <= nowUtc);
        if (country is not null)
        {
            var lower = country.ToLowerInvariant();
            due = due.Where(card => card.Country != null && card.Country.ToLower() == lower);
        }

        if (topic is not null)
        {
            // The topic is the picture's rating, read where it is kept.
            due = due.Where(card => dbContext.AiQuizItems.Any(item => item.ChunkId == card.ChunkId && item.Topic == topic));
        }

        return await due.OrderBy(card => card.DueAtUtc).Take(Math.Max(1, max)).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlySet<Guid>> ReadChunkIdsAsync(ulong userId, CancellationToken cancellationToken = default) =>
        (await dbContext.AiQuizPracticeCards
            .AsNoTracking()
            .Where(card => card.UserId == userId)
            .Select(card => card.ChunkId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false)).ToHashSet();

    public async Task<QuizPracticeProgress> ReadProgressAsync(ulong userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var cards = await dbContext.AiQuizPracticeCards
            .AsNoTracking()
            .Where(card => card.UserId == userId)
            .Select(card => new { Learnt = card.LearntAtUtc != null, card.DueAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new QuizPracticeProgress(
            cards.Count(card => !card.Learnt && card.DueAtUtc <= nowUtc),
            cards.Count(card => !card.Learnt),
            cards.Count(card => card.Learnt));
    }
}
