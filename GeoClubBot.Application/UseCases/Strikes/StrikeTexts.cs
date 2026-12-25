using System.Globalization;
using System.Text;
using Entities;
using UseCases.UseCases.CountryChallenges.Rendering;

namespace UseCases.UseCases.Strikes;

/// <summary>What members are told about their own strikes, in the message about a new one and in <c>/my-activity strikes</c>.</summary>
public static class StrikeTexts
{
    /// <summary>
    /// Said to a member over the limit. Removing someone is an admin's decision, so it is not announced as certain.
    /// </summary>
    public const string OutOfStrikes =
        "You are out of strikes, which can cost you your place in the club. An admin decides that, so please talk to one " +
        "if something kept you from playing.";

    /// <summary>E.g. <c>1 of 2 strikes</c>, or <c>3 strikes, only 2 allowed</c> once over the limit.</summary>
    public static string Count(int numStrikes, int maxNumStrikes) =>
        numStrikes > maxNumStrikes
            ? Invariant($"{Strikes(numStrikes)}, only {maxNumStrikes} allowed")
            : Invariant($"{numStrikes} of {Strikes(maxNumStrikes)}");

    /// <param name="missed">The requirements missed, which are the reason given for the strike.</param>
    /// <param name="individualTargetReason">Why the member's own targets were lower, if they were.</param>
    public static string MissedWeeklyCheck(
        string clubName, IReadOnlyList<ActivityRequirementResult> missed, string? individualTargetReason,
        int numStrikes, int maxNumStrikes, DateTimeOffset expiresAt)
    {
        var reason = new StringBuilder(
            $"⚠️ You got a strike in the weekly check of **{CountryChallengeMessages.EscapeMarkdown(clubName)}**.");
        if (missed.Count > 0)
        {
            reason.Append($"\n**Reason:** you missed {Join([.. missed.Select(Describe)])}.");
            if (!string.IsNullOrWhiteSpace(individualTargetReason))
            {
                reason.Append($" Your targets were lower this time: {individualTargetReason}.");
            }
        }

        return NewStrike(reason.ToString(), numStrikes, maxNumStrikes, expiresAt);
    }

    public static string AddedByAdmin(
        DateTimeOffset givenAt, int numStrikes, int maxNumStrikes, DateTimeOffset expiresAt) =>
        NewStrike($"⚠️ An admin gave you a strike, dated {Date(givenAt)}.", numStrikes, maxNumStrikes, expiresAt);

    /// <summary>The expiry as Discord shows it in the reader's time zone, e.g. "12 March 2027 (in 3 months)".</summary>
    public static string Expiry(DateTimeOffset expiresAt) =>
        Invariant($"{Date(expiresAt)} (<t:{expiresAt.ToUnixTimeSeconds()}:R>)");

    /// <summary>
    /// The UTC day as a Discord date. It is given by its noon: a strike added by hand is stored at midnight, which
    /// would show as the day before to readers west of UTC.
    /// </summary>
    public static string Date(DateTimeOffset at)
    {
        var noon = new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero).AddHours(12);
        return Invariant($"<t:{noon.ToUnixTimeSeconds()}:D>");
    }

    private static string NewStrike(string reason, int numStrikes, int maxNumStrikes, DateTimeOffset expiresAt)
    {
        var outOfStrikes = numStrikes > maxNumStrikes ? $"\n{OutOfStrikes}" : "";

        return $"{reason}\n\n" +
               $"You now have **{Count(numStrikes, maxNumStrikes)}**. This one expires on {Expiry(expiresAt)}.{outOfStrikes}\n\n" +
               "Type `/my-activity strikes` in the server to see your strikes and excuses. " +
               "If you think this is a mistake, please contact an admin.";
    }

    private static string Describe(ActivityRequirementResult result) => result.Kind switch
    {
        ClubXpActivityKind.DailyChallengeOrDuel => Invariant($"the daily streak ({result.Actual} of {result.Target} {(result.Target == 1 ? "day" : "days")})"),
        _ => Invariant($"the {result.Label} ({result.Actual} of {result.Target})")
    };

    private static string Join(IReadOnlyList<string> parts) => parts switch
    {
        [var only] => only,
        [var first, var second] => $"both {first} and {second}",
        _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}"
    };

    private static string Strikes(int number) => Invariant($"{number} strike{(number == 1 ? "" : "s")}");

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
