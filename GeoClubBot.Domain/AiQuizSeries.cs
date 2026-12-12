namespace Entities;

/// <summary>
/// A run of quiz questions posted one after another in one channel (#576): a quiz night. Its rounds are
/// drawn when it starts, so no member waits for a picture to be rated mid-series; each stays open for
/// <see cref="QuestionSeconds"/>, then its answer is shown and the next is posted. It ends after the last,
/// or when its asker or an admin stops it, with a scoreboard of the series alone.
/// </summary>
public class AiQuizSeries : BaseEntity
{
    public Guid Id { get; private set; }

    public ulong ChannelId { get; private set; }

    public ulong AskedByUserId { get; private set; }

    /// <summary>The questions drawn for it, which may be fewer than were asked for.</summary>
    public int QuestionCount { get; private set; }

    /// <summary>How long each question stays open.</summary>
    public int QuestionSeconds { get; private set; }

    public DateTimeOffset StartedAtUtc { get; private set; }

    public DateTimeOffset? EndedAtUtc { get; private set; }

    /// <summary>Who stopped it before its last question; null when it ran to the end or still runs.</summary>
    public ulong? StoppedByUserId { get; private set; }

    public bool IsRunning => EndedAtUtc is null;

    public static AiQuizSeries Create(ulong channelId, ulong askedByUserId, int questionCount, TimeSpan perQuestion, DateTimeOffset startedAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(questionCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perQuestion, TimeSpan.FromSeconds(1));

        return new AiQuizSeries
        {
            Id = Guid.NewGuid(),
            ChannelId = channelId,
            AskedByUserId = askedByUserId,
            QuestionCount = questionCount,
            QuestionSeconds = (int)perQuestion.TotalSeconds,
            StartedAtUtc = startedAtUtc
        };
    }

    /// <summary>Ends the series; false when it had ended already.</summary>
    /// <param name="stoppedByUserId">Who stopped it early; null when it ran to the end.</param>
    public bool End(DateTimeOffset nowUtc, ulong? stoppedByUserId = null)
    {
        if (!IsRunning)
        {
            return false;
        }

        EndedAtUtc = nowUtc;
        StoppedByUserId = stoppedByUserId;
        return true;
    }

    private AiQuizSeries()
    {
    }
}
