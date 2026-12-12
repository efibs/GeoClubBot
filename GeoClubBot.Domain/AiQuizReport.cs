namespace Entities;

/// <summary>Why a member flagged a quiz question (#582).</summary>
public enum AiQuizReportReason
{
    /// <summary>The picture tells the answer: writing, a flag, a labelled map.</summary>
    GivesAnswerAway = 0,

    /// <summary>The answer marked right is not.</summary>
    WrongAnswer = 1,

    TooEasy = 2,

    /// <summary>The picture or the question says too little to answer.</summary>
    Unclear = 3
}

/// <summary>
/// One member's 🚩 on a picture's question of one kind (#582). Kept for good, to improve the rating prompt
/// later. A report an admin answered by reinstating the question is dismissed: it no longer counts
/// towards retiring it.
/// </summary>
public class AiQuizReport
{
    public Guid Id { get; private set; }

    public Guid ChunkId { get; private set; }

    public AiQuizQuestionKind Kind { get; private set; }

    /// <summary>The round it was reported from, for the picture and options as shown.</summary>
    public Guid RoundId { get; private set; }

    public ulong UserId { get; private set; }

    /// <summary>Whether the reporter could retire questions; their report alone retires it.</summary>
    public bool ByAdmin { get; private set; }

    public AiQuizReportReason Reason { get; private set; }

    public DateTimeOffset ReportedAtUtc { get; private set; }

    /// <summary>When an admin reinstated the question after this report; null while it counts.</summary>
    public DateTimeOffset? DismissedAtUtc { get; private set; }

    public static AiQuizReport Create(AiQuizRound round, ulong userId, bool byAdmin, AiQuizReportReason reason, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(round);

        return new AiQuizReport
        {
            Id = Guid.NewGuid(),
            ChunkId = round.ChunkId,
            Kind = round.Kind,
            RoundId = round.Id,
            UserId = userId,
            ByAdmin = byAdmin,
            Reason = reason,
            ReportedAtUtc = nowUtc
        };
    }

    public void Dismiss(DateTimeOffset nowUtc) => DismissedAtUtc ??= nowUtc;

    private AiQuizReport()
    {
    }
}

/// <summary>
/// A picture's question of one kind that is never drawn again (#582): retired by an admin, or by enough
/// members' reports. Kept apart from the rating, so it outlives the picture being rated again.
/// </summary>
public class AiQuizRetiredQuestion
{
    public Guid ChunkId { get; private set; }

    public AiQuizQuestionKind Kind { get; private set; }

    public DateTimeOffset RetiredAtUtc { get; private set; }

    /// <summary>The admin who retired it, or the member whose report made it enough.</summary>
    public ulong RetiredByUserId { get; private set; }

    /// <summary>The reason of the report that retired it; null when an admin retired it without one.</summary>
    public AiQuizReportReason? Reason { get; private set; }

    public static AiQuizRetiredQuestion Create(Guid chunkId, AiQuizQuestionKind kind, ulong retiredByUserId, AiQuizReportReason? reason, DateTimeOffset nowUtc) =>
        new()
        {
            ChunkId = chunkId,
            Kind = kind,
            RetiredByUserId = retiredByUserId,
            Reason = reason,
            RetiredAtUtc = nowUtc
        };

    private AiQuizRetiredQuestion()
    {
    }
}

/// <summary>
/// When reports retire a quiz question (#582): an admin's at once, else <paramref name="MembersToRetire"/>
/// different members' that still count.
/// </summary>
public sealed record AiQuizReportRule(int MembersToRetire)
{
    public bool Retires(IEnumerable<AiQuizReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);

        var counting = reports.Where(report => report.DismissedAtUtc is null).ToList();
        return counting.Any(report => report.ByAdmin)
               || counting.Select(report => report.UserId).Distinct().Count() >= Math.Max(1, MembersToRetire);
    }
}
