using Utilities;

namespace UseCases.UseCases.Excuses;

/// <summary>
/// The days an admin enters for an excuse, as the moments it is stored with. They are whole UTC days and both
/// count: every way to enter an excuse goes through here, so that the same dates always mean the same (#687).
/// </summary>
public static class ExcuseDays
{
    /// <summary>
    /// From the first moment of <paramref name="firstDay"/> to the last one of <paramref name="lastDay"/>, or a
    /// validation error when the first day lies after the last.
    /// </summary>
    public static Result<TimeRange> ToTimeRange(DateOnly firstDay, DateOnly lastDay) =>
        firstDay > lastDay
            ? Error.Validation("excuse.days_reversed", "The excuse's first day lies after its last day.")
            : new TimeRange(
                new DateTimeOffset(firstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                new DateTimeOffset(lastDay.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero));
}
