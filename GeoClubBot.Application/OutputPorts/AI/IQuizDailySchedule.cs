namespace UseCases.OutputPorts.AI;

/// <summary>When the daily quiz question is posted (#577): its schedule, in its own time zone.</summary>
public interface IQuizDailySchedule
{
    /// <summary>The day <paramref name="nowUtc"/> falls on in the schedule's time zone: the date a question posted now is of.</summary>
    DateOnly DayOf(DateTimeOffset nowUtc);

    /// <summary>The next time a daily question is due after <paramref name="nowUtc"/>: when the one posted now is revealed.</summary>
    DateTimeOffset NextAfter(DateTimeOffset nowUtc);
}
