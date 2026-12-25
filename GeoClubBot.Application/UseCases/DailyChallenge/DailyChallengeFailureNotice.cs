using System.Text;

namespace UseCases.UseCases.DailyChallenge;

/// <summary>One step of a daily challenge run that failed, and why.</summary>
internal sealed record DailyChallengeFailure(string Step, string Reason)
{
    private const int MaxReasonLength = 250;

    public static DailyChallengeFailure Of(string step, Exception exception)
    {
        // The outer message alone is often no reason ("See the inner exception for details"), and the
        // innermost alone can say less than the outer one ("A task was canceled"), so both are given.
        var cause = exception.GetBaseException();
        var reason = cause.Message == exception.Message
            ? exception.Message
            : $"{exception.Message} ({cause.Message})";

        // On one line, so that every failure stays one entry of the list.
        var words = reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return new DailyChallengeFailure(
            step,
            DailyChallengeFailureNotice.Shorten(string.Join(' ', words), MaxReasonLength));
    }
}

/// <summary>
/// The technical notice the admins get when part of a daily challenge run failed (#652). The members
/// only read what the failure means for them.
/// </summary>
internal static class DailyChallengeFailureNotice
{
    /// <summary>Discord's limit for one message.</summary>
    internal const int MaxLength = 2000;

    public static string Render(IReadOnlyCollection<DailyChallengeFailure> failures)
    {
        var builder = new StringBuilder(":warning: **Daily challenge: these steps failed**");

        // One outage usually fails several steps for the same reason, which then is told once.
        foreach (var sameReason in failures.GroupBy(f => f.Reason, StringComparer.Ordinal))
        {
            builder.Append("\n- ");
            builder.AppendJoin(", ", sameReason.Select(f => f.Step));
            builder.Append(": ");
            builder.Append(sameReason.Key);
        }

        return Shorten(builder.ToString(), MaxLength);
    }

    internal static string Shorten(string text, int maxLength) =>
        text.Length <= maxLength ? text : $"{text[..(maxLength - 1)]}…";
}
