namespace Entities;

/// <summary>
/// A member's daily streak (#577): the daily questions in a row they answered right, counted back from the
/// latest. A wrong answer ends it, and so does a day's question they left unanswered once its answer is
/// out; today's, still open and not yet answered, neither counts nor ends it.
/// </summary>
public static class AiQuizDailyStreak
{
    /// <summary>One daily question as the member left it: whether its answer is out, and their guess (null when none).</summary>
    public readonly record struct Day(bool Revealed, bool? Right);

    /// <param name="newestFirst">The daily questions, newest first.</param>
    public static int Of(IEnumerable<Day> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        var streak = 0;
        foreach (var day in newestFirst)
        {
            if (day.Right is null && !day.Revealed && streak == 0)
            {
                continue;
            }

            if (day.Right is not true)
            {
                break;
            }

            streak++;
        }

        return streak;
    }
}
