using Entities;

namespace UseCases.OutputPorts.Repositories;

/// <summary>One answer a member gave, as their quiz stats (#586) read it.</summary>
/// <param name="Region">For a "where in X" question, the region that was right; null otherwise.</param>
/// <param name="Chosen">The answer they picked.</param>
public sealed record QuizAnswerRecord(
    AiQuizQuestionKind Kind,
    string? Country,
    string? Region,
    AiQuizTopic? Topic,
    bool Correct,
    string Chosen);

/// <summary>One member's quiz record over a period: points, right answers, answers.</summary>
public sealed record QuizScoreLine(ulong UserId, int Points, int Right, int Answered);

/// <summary>How members have done on a picture's question of one kind, over every time it was asked.</summary>
public sealed record QuizTally(int Guesses, int Right)
{
    public static readonly QuizTally None = new(0, 0);
}

/// <summary>A member's right answers in a row (#587): the run going on now, and the longest ever.</summary>
public sealed record QuizStreak(int Current, int Best)
{
    public static readonly QuizStreak None = new(0, 0);
}

public interface IAiQuizRoundRepository
{
    void Add(AiQuizRound round);

    /// <summary>A round with its guesses, tracked for changes; null when there is none.</summary>
    Task<AiQuizRound?> ReadAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Every answer <paramref name="userId"/> gave, as their quiz stats (#586) read it.</summary>
    Task<IReadOnlyList<QuizAnswerRecord>> ReadAnswersAsync(ulong userId, CancellationToken cancellationToken = default);

    /// <summary>Whether the daily question of <paramref name="date"/> was posted (#577).</summary>
    Task<bool> HasDailyAsync(DateOnly date, CancellationToken cancellationToken = default);

    /// <summary>The members' daily streaks (#577) from their saved guesses; members with none are left out.</summary>
    Task<IReadOnlyDictionary<ulong, int>> ReadDailyStreaksAsync(IReadOnlyCollection<ulong> userIds, CancellationToken cancellationToken = default);

    /// <summary>Takes away rounds never posted: the queued questions of a stopped series (#576).</summary>
    void Remove(IEnumerable<AiQuizRound> rounds);

    /// <summary>A series' rounds with their guesses, tracked, in the order they are asked (#576).</summary>
    Task<IReadOnlyList<AiQuizRound>> ReadSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Questions asked on their own whose answer is due to be shown and is not yet, with their guesses,
    /// tracked; oldest first. A series moves its own questions on (#576).
    /// </summary>
    Task<IReadOnlyList<AiQuizRound>> ReadDueAsync(DateTimeOffset nowUtc, int max, CancellationToken cancellationToken = default);

    /// <summary>Guesses at the picture's questions so far, saved ones only, by the kind of question asked.</summary>
    Task<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>> ReadTalliesAsync(Guid chunkId, CancellationToken cancellationToken = default);

    /// <summary>Every member's record since <paramref name="sinceUtc"/> (all time when null), best first.</summary>
    Task<IReadOnlyList<QuizScoreLine>> ReadScoresAsync(DateTimeOffset? sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// The members' answer streaks from their saved guesses: the run of their latest guess, and their
    /// longest. Members who never guessed are left out.
    /// </summary>
    Task<IReadOnlyDictionary<ulong, QuizStreak>> ReadStreaksAsync(IReadOnlyCollection<ulong> userIds, CancellationToken cancellationToken = default);
}
