using System.Globalization;
using GeoClubBot.Discord.Services;
using UseCases.UseCases.Strikes;
using Utilities;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Activity;

/// <summary>Renders <c>/my-activity strikes</c>: the member's own strikes and excuses.</summary>
public static class OwnStrikesFormatter
{
    public static IReadOnlyList<ListSection> Render(MemberStrikesAndExcuses own, DateTimeOffset now) =>
    [
        new ListSection("## ⚠️ Your strikes", [.. DescribeStrikes(own)]),
        new ListSection("## 🏖️ Your excuses",
            own.Excuses.Count == 0
                ? ["You have no current or upcoming excuses."]
                : [.. own.Excuses.Select(e => $"- {Day(e.From)} – {Day(e.To)} ({(e.From > now ? "upcoming" : "current")})")])
    ];

    private static IEnumerable<string> DescribeStrikes(MemberStrikesAndExcuses own)
    {
        var numStrikes = own.ActiveStrikes.Count;
        yield return $"You have **{StrikeTexts.Count(numStrikes, own.MaxNumStrikes)}**.{(numStrikes == 0 ? " ✅" : "")}";

        foreach (var strike in own.ActiveStrikes)
        {
            yield return $"- from {StrikeTexts.Date(strike.GivenAt)}, expires on {StrikeTexts.Expiry(strike.ExpiresAt)}";
        }

        if (numStrikes > own.MaxNumStrikes)
        {
            yield return StrikeTexts.OutOfStrikes;
        }
    }

    // Admins enter an excuse's first and last day as UTC days. A Discord timestamp would show the end of
    // the last day as the day after, east of UTC.
    private static string Day(DateTimeOffset at) =>
        at.UtcDateTime.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
}
