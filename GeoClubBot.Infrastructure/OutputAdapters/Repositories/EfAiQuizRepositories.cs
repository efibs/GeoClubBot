using Entities;
using Infrastructure.OutputAdapters.DataAccess;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.Repositories;

namespace Infrastructure.OutputAdapters.Repositories;

public class EfAiQuizItemRepository(GeoClubBotDbContext dbContext) : IAiQuizItemRepository
{
    public async Task<IReadOnlyList<AiQuizItem>> DrawAsync(QuizItemDraw draw, int count, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draw);

        var kinds = draw.Kinds.ToList();
        var difficulties = draw.Difficulties.ToList();
        var questions = dbContext.AiQuizItemQuestions
            .Where(question => kinds.Contains(question.Kind) && difficulties.Contains(question.Difficulty))
            .Where(question => !dbContext.AiQuizRetiredQuestions.Any(retired => retired.ChunkId == question.ChunkId && retired.Kind == question.Kind))
            .Select(question => question.ChunkId);

        var query = dbContext.AiQuizItems
            .AsNoTracking()
            .Where(item => item.Version == draw.Version && questions.Contains(item.ChunkId));

        if (draw.Countries is { Count: > 0 } countries)
        {
            var spellings = countries.ToList();
            query = query.Where(item => item.Country != null && spellings.Contains(item.Country));
        }

        if (draw.Topic is { } topic)
        {
            query = query.Where(item => item.Topic == topic);
        }

        if (draw.ExcludedChunkIds is { Count: > 0 } excludedIds)
        {
            var ids = excludedIds.ToList();
            query = query.Where(item => !ids.Contains(item.ChunkId));
        }

        if (draw.ExcludedSourceType is { } excluded)
        {
            query = query.Where(item => item.SourceType == null || item.SourceType != excluded);
        }

        // Never asked first, then asked longest ago; at random among equals.
        var chunkIds = await query
            .Select(item => new
            {
                item.ChunkId,
                LastAsked = dbContext.AiQuizRounds
                    .Where(round => round.ChunkId == item.ChunkId)
                    .Max(round => (DateTimeOffset?)round.AskedAtUtc)
            })
            .OrderBy(item => item.LastAsked != null)
            .ThenBy(item => item.LastAsked)
            .ThenBy(_ => EF.Functions.Random())
            .Select(item => item.ChunkId)
            .Take(Math.Max(1, count))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (chunkIds.Count == 0)
        {
            return [];
        }

        var items = await dbContext.AiQuizItems
            .AsNoTracking()
            .Include(item => item.Questions)
            .Where(item => chunkIds.Contains(item.ChunkId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. chunkIds.Select(id => items.First(item => item.ChunkId == id))];
    }

    public async Task<IReadOnlySet<Guid>> ReadAskableAsync(IReadOnlyCollection<Guid> chunkIds, int version, CancellationToken cancellationToken = default)
    {
        if (chunkIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = chunkIds.ToList();
        return (await dbContext.AiQuizItems
            .AsNoTracking()
            .Where(item => item.Version == version && ids.Contains(item.ChunkId) && item.Questions.Any())
            .Select(item => item.ChunkId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false)).ToHashSet();
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadContentHashesAsync(
        IReadOnlyCollection<Guid> chunkIds,
        int version,
        CancellationToken cancellationToken = default)
    {
        if (chunkIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var ids = chunkIds.ToList();
        return await dbContext.AiQuizItems
            .AsNoTracking()
            .Where(item => item.Version == version && ids.Contains(item.ChunkId))
            .ToDictionaryAsync(item => item.ChunkId, item => item.ContentHash, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<AiQuizItemQuestion?> ReadQuestionAsync(Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default) =>
        dbContext.AiQuizItemQuestions.FirstOrDefaultAsync(question => question.ChunkId == chunkId && question.Kind == kind, cancellationToken);

    public async Task ReplaceAsync(AiQuizItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        // At once rather than with the unit of work, so the new rating's insert never meets the old row.
        await dbContext.AiQuizItems
            .Where(existing => existing.ChunkId == item.ChunkId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        dbContext.AiQuizItems.Add(item);
    }

    public async Task RemoveAsync(IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken = default)
    {
        if (chunkIds.Count == 0)
        {
            return;
        }

        var ids = chunkIds.ToList();
        await dbContext.AiQuizItems
            .Where(item => ids.Contains(item.ChunkId))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task WithholdAsync(
        IReadOnlyCollection<Guid> chunkIds,
        IReadOnlyCollection<AiQuizQuestionKind> kinds,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (chunkIds.Count == 0 || kinds.Count == 0)
        {
            return;
        }

        var ids = chunkIds.ToList();
        var withheld = kinds.ToList();
        await dbContext.AiQuizItemQuestions
            .Where(question => ids.Contains(question.ChunkId) && withheld.Contains(question.Kind))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        // In SQL: EF does not translate adding to an array column in an update.
        var chunks = ids.ToArray();
        await dbContext.Database
            .ExecuteSqlAsync(
                $"""
                 UPDATE "AiQuizItems" SET "Withheld" = array_append("Withheld", {reason}::text)
                 WHERE "ChunkId" = ANY({chunks}) AND NOT ({reason}::text = ANY("Withheld"))
                 """,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<QuizReviewEntry?> ReadReviewAsync(QuizReviewQueue queue, int version, int skip, CancellationToken cancellationToken = default)
    {
        var questions = queue switch
        {
            QuizReviewQueue.Retired =>
                from question in dbContext.AiQuizItemQuestions
                join retired in dbContext.AiQuizRetiredQuestions
                    on new { question.ChunkId, question.Kind } equals new { retired.ChunkId, retired.Kind }
                orderby retired.RetiredAtUtc descending, question.ChunkId, question.Kind
                select new { question.ChunkId, question.Kind },
            _ =>
                from question in dbContext.AiQuizItemQuestions
                join item in dbContext.AiQuizItems on question.ChunkId equals item.ChunkId
                let open = dbContext.AiQuizReports.Count(report =>
                    report.ChunkId == question.ChunkId && report.Kind == question.Kind && report.DismissedAtUtc == null)
                where item.Version == version
                      && !dbContext.AiQuizRetiredQuestions.Any(retired => retired.ChunkId == question.ChunkId && retired.Kind == question.Kind)
                      && (open > 0 || question.ReviewedAtUtc == null)
                orderby open descending, item.RatedAtUtc descending, question.ChunkId, question.Kind
                select new { question.ChunkId, question.Kind }
        };

        var count = await questions.CountAsync(cancellationToken).ConfigureAwait(false);
        var at = await questions.Skip(Math.Max(0, skip)).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (at is null)
        {
            return null;
        }

        var reviewed = await dbContext.AiQuizItems
            .AsNoTracking()
            .Include(item => item.Questions)
            .FirstAsync(item => item.ChunkId == at.ChunkId, cancellationToken)
            .ConfigureAwait(false);
        return new QuizReviewEntry(reviewed, reviewed.Questions.First(question => question.Kind == at.Kind), count);
    }

    public async Task<(int Rated, int WithQuestions)> CountAsync(int version, CancellationToken cancellationToken = default)
    {
        var rated = await dbContext.AiQuizItems.CountAsync(item => item.Version == version, cancellationToken).ConfigureAwait(false);
        var withQuestions = await dbContext.AiQuizItems
            .CountAsync(item => item.Version == version && item.Questions.Count > 0, cancellationToken)
            .ConfigureAwait(false);
        return (rated, withQuestions);
    }
}

public class EfAiQuizRoundRepository(GeoClubBotDbContext dbContext) : IAiQuizRoundRepository
{
    public void Add(AiQuizRound round) => dbContext.AiQuizRounds.Add(round);

    public void Remove(IEnumerable<AiQuizRound> rounds) => dbContext.AiQuizRounds.RemoveRange(rounds);

    /// <summary>Daily questions read back for a streak: more than a year of them is no streak anyone keeps.</summary>
    private const int DailyStreakDays = 400;

    public async Task<IReadOnlyList<QuizAnswerRecord>> ReadAnswersAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        var answers = await dbContext.AiQuizGuesses
            .AsNoTracking()
            .Where(guess => guess.UserId == userId)
            .Join(dbContext.AiQuizRounds, guess => guess.RoundId, round => round.Id, (guess, round) => new
            {
                round.Kind,
                round.CountryName,
                round.Options,
                round.CorrectIndex,
                Topic = dbContext.AiQuizItems.Where(item => item.ChunkId == round.ChunkId).Select(item => item.Topic).FirstOrDefault(),
                guess.Correct,
                guess.OptionIndex
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return answers
            .Select(answer => new QuizAnswerRecord(
                answer.Kind,
                // A "which country" round's country is its right answer; the others name the one they are within.
                answer.Kind == AiQuizQuestionKind.Country ? answer.Options.ElementAtOrDefault(answer.CorrectIndex) : answer.CountryName,
                answer.Kind == AiQuizQuestionKind.Region ? answer.Options.ElementAtOrDefault(answer.CorrectIndex) : null,
                answer.Topic,
                answer.Correct,
                answer.Options.ElementAtOrDefault(answer.OptionIndex) ?? string.Empty))
            .ToList();
    }

    public Task<bool> HasDailyAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        dbContext.AiQuizRounds.AnyAsync(round => round.DailyDate == date, cancellationToken);

    public async Task<IReadOnlyDictionary<ulong, int>> ReadDailyStreaksAsync(IReadOnlyCollection<ulong> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<ulong, int>();
        }

        var days = await dbContext.AiQuizRounds
            .AsNoTracking()
            .Where(round => round.DailyDate != null)
            .OrderByDescending(round => round.DailyDate)
            .Take(DailyStreakDays)
            .Select(round => new { round.Id, Revealed = round.RevealedAtUtc != null })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var ids = days.Select(day => day.Id).ToList();
        var users = userIds.ToList();
        var guesses = await dbContext.AiQuizGuesses
            .AsNoTracking()
            .Where(guess => ids.Contains(guess.RoundId) && users.Contains(guess.UserId))
            .Select(guess => new { guess.RoundId, guess.UserId, guess.Correct })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var byUser = guesses.ToLookup(guess => guess.UserId);

        var streaks = new Dictionary<ulong, int>();
        foreach (var user in byUser)
        {
            var right = user.ToDictionary(guess => guess.RoundId, guess => guess.Correct);
            streaks[user.Key] = AiQuizDailyStreak.Of(days.Select(day =>
                new AiQuizDailyStreak.Day(day.Revealed, right.TryGetValue(day.Id, out var correct) ? correct : null)));
        }

        return streaks;
    }

    public async Task<IReadOnlyList<AiQuizRound>> ReadSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default) =>
        await dbContext.AiQuizRounds
            .Include(round => round.Guesses)
            .Where(round => round.SeriesId == seriesId)
            .OrderBy(round => round.SeriesPosition)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<AiQuizRound?> ReadAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AiQuizRounds
            .Include(round => round.Guesses)
            .FirstOrDefaultAsync(round => round.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AiQuizRound>> ReadDueAsync(DateTimeOffset nowUtc, int max, CancellationToken cancellationToken = default) =>
        await dbContext.AiQuizRounds
            .Include(round => round.Guesses)
            .Where(round => round.RevealedAtUtc == null && round.RevealAtUtc <= nowUtc && round.SeriesId == null && round.PracticeUserId == null)
            .OrderBy(round => round.RevealAtUtc)
            .Take(Math.Max(1, max))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>> ReadTalliesAsync(Guid chunkId, CancellationToken cancellationToken = default)
    {
        var tallies = await dbContext.AiQuizRounds
            .AsNoTracking()
            .Where(round => round.ChunkId == chunkId)
            .SelectMany(round => round.Guesses, (round, guess) => new { round.Kind, guess.Correct })
            .GroupBy(guess => guess.Kind)
            .Select(group => new { Kind = group.Key, Guesses = group.Count(), Right = group.Count(guess => guess.Correct) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return tallies.ToDictionary(tally => tally.Kind, tally => new QuizTally(tally.Guesses, tally.Right));
    }

    public async Task<IReadOnlyList<QuizScoreLine>> ReadScoresAsync(DateTimeOffset? sinceUtc, CancellationToken cancellationToken = default)
    {
        var guesses = dbContext.AiQuizGuesses.AsNoTracking();
        if (sinceUtc is { } since)
        {
            guesses = guesses.Where(guess => guess.AnsweredAtUtc >= since);
        }

        var lines = await guesses
            .GroupBy(guess => guess.UserId)
            .Select(group => new
            {
                UserId = group.Key,
                Points = group.Sum(guess => guess.Points),
                Right = group.Count(guess => guess.Correct),
                Answered = group.Count()
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. lines
                .Select(line => new QuizScoreLine(line.UserId, line.Points, line.Right, line.Answered))
                .OrderByDescending(line => line.Points)
                .ThenByDescending(line => line.Right)
                .ThenBy(line => line.Answered)
                .ThenBy(line => line.UserId)
        ];
    }

    public async Task<IReadOnlyDictionary<ulong, QuizStreak>> ReadStreaksAsync(
        IReadOnlyCollection<ulong> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<ulong, QuizStreak>();
        }

        var ids = userIds.Distinct().ToList();
        var streaks = await dbContext.AiQuizGuesses
            .AsNoTracking()
            .Where(guess => ids.Contains(guess.UserId))
            .GroupBy(guess => guess.UserId)
            .Select(group => new
            {
                UserId = group.Key,
                Current = group.OrderByDescending(guess => guess.AnsweredAtUtc).ThenByDescending(guess => guess.RoundId).Select(guess => guess.Streak).First(),
                Best = group.Max(guess => guess.Streak)
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return streaks.ToDictionary(streak => streak.UserId, streak => new QuizStreak(streak.Current, streak.Best));
    }
}
