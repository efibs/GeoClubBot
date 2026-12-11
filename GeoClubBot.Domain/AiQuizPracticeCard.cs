namespace Entities;

/// <summary>
/// A question in a member's practice queue (#579): one they missed, coming back after 1, 3, 7 and 21 days
/// while they keep getting it right, and learnt after that. A wrong answer starts it again at 1 day.
/// </summary>
public sealed class AiQuizPracticeCard
{
    /// <summary>The waits between a question's returns, step by step: once answered right after the last, it is learnt.</summary>
    public static readonly IReadOnlyList<TimeSpan> Intervals = [TimeSpan.FromDays(1), TimeSpan.FromDays(3), TimeSpan.FromDays(7), TimeSpan.FromDays(21)];

    public ulong UserId { get; private set; }

    public Guid ChunkId { get; private set; }

    public AiQuizQuestionKind Kind { get; private set; }

    /// <summary>The wait being served, an index into <see cref="Intervals"/>; equal to their count once learnt.</summary>
    public int Step { get; private set; }

    /// <summary>When the question comes back.</summary>
    public DateTimeOffset DueAtUtc { get; private set; }

    /// <summary>When it was learnt; null while it still comes back.</summary>
    public DateTimeOffset? LearntAtUtc { get; private set; }

    /// <summary>The question's country, for the practice's country filter: its answer for "which country", else the one it is within.</summary>
    public string? Country { get; private set; }

    public bool IsLearnt => LearntAtUtc is not null;

    /// <summary>A question the member got wrong: back in a day.</summary>
    public static AiQuizPracticeCard Missed(ulong userId, Guid chunkId, AiQuizQuestionKind kind, string? country, DateTimeOffset nowUtc) =>
        new()
        {
            UserId = userId,
            ChunkId = chunkId,
            Kind = kind,
            Country = country,
            Step = 0,
            DueAtUtc = nowUtc + Intervals[0]
        };

    /// <summary>The member answered it again: a right answer moves it a step on (learnt after the last), a wrong one back to a day.</summary>
    public void Answered(bool right, DateTimeOffset nowUtc)
    {
        if (!right)
        {
            Step = 0;
            LearntAtUtc = null;
            DueAtUtc = nowUtc + Intervals[0];
            return;
        }

        if (IsLearnt)
        {
            return;
        }

        Step++;
        if (Step >= Intervals.Count)
        {
            LearntAtUtc = nowUtc;
            DueAtUtc = nowUtc;
            return;
        }

        DueAtUtc = nowUtc + Intervals[Step];
    }

    private AiQuizPracticeCard()
    {
    }
}
