using System.Globalization;
using Discord;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.AI;
using GeoClubBot.Discord.Services;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Activity;

/// <summary>Renders the <c>/member-activity statistics</c> replies.</summary>
internal static class ActivityStatisticsFormatter
{
    private static readonly Color StatisticsColor = new(0x34, 0x98, 0xDB);
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // The quartiles of fewer figures say nothing the other fields do not.
    private const int MinFiguresForMiddleHalf = 4;

    public static EmbedBuilder BuildMemberEmbed(PlayerStatistics statistics)
    {
        var embed = Embed($"📊 {statistics.Nickname}'s statistics");

        if (statistics.NumHistoryEntries == 0)
        {
            return embed.WithDescription(
                "Nothing to show yet. Statistics start with the second weekly check after joining the club, "
                + "because the week of joining does not count.");
        }

        embed
            .WithDescription(
                $"All XP gained per weekly check (not only rule XP) in their current club, "
                + $"over {Count(statistics.NumHistoryEntries, "weekly check")} "
                + $"since {statistics.HistorySince.ToString("MMM d, yyyy", Invariant)}.")
            .AddField("Average", Xp(statistics.AveragePoints), inline: true)
            .AddField("Median", Xp(statistics.MedianPoints), inline: true)
            .AddField("Best week", Xp(statistics.MaxPoints), inline: true)
            .AddField("Lowest week", Xp(statistics.MinPoints), inline: true);

        return AddMiddleHalf(
            embed, statistics.NumHistoryEntries, statistics.FirstQuartilePoints, statistics.ThirdQuartilePoints, "weeks");
    }

    public static EmbedBuilder BuildClubEmbed(ClubStatistics statistics)
    {
        var embed = Embed($"📊 {statistics.ClubName}'s statistics")
            .WithDescription(
                "How the members compare in their average XP per weekly check (all XP, not only rule XP). "
                + $"Counted: {Count(statistics.NumMembers, "member")} with at least one full week in the club.")
            .AddField("Average", Xp(statistics.AverageAveragePoints), inline: true)
            .AddField("Median", Xp(statistics.MedianAveragePoints), inline: true)
            .AddField("Highest member average", Xp(statistics.MaxAveragePoints), inline: true)
            .AddField("Lowest member average", Xp(statistics.MinAveragePoints), inline: true);

        return AddMiddleHalf(
            embed, statistics.NumMembers, statistics.FirstQuartileAveragePoints, statistics.ThirdQuartileAveragePoints, "members");
    }

    /// <summary>The line above the chart of <c>member-history</c>.</summary>
    public static string DescribeHistory(string nickname, int checks) =>
        $"XP **{Format.Sanitize(nickname)}** gained per weekly check (all XP, not only rule XP), {LastChecks(checks)} at most:";

    public static ListSection BuildLeaderboard(string clubName, IReadOnlyList<ClubMemberAverageXp> members, int checks) =>
        new(
            $"## 🏆 {Format.Sanitize(clubName)}: average rule XP per weekly check ({LastChecks(checks)})",
            [
                .. members.Select((member, index) => string.Create(
                    Invariant, $"{index + 1}. {Format.Sanitize(member.Nickname)} — {member.AverageXp:N1} XP"))
            ]);

    /// <summary>Members with fewer checks than asked for are left out, so a long period can leave nobody.</summary>
    public static string DescribeEmptyLeaderboard(string clubName, int checks) =>
        $"No member of {Format.Sanitize(clubName)} can be ranked yet: that takes {Count(checks, "full week")} between weekly checks "
        + "without an excuse, and the week of joining does not count."
        + (checks > 1 ? " Try a smaller number of weekly checks." : "");

    private static EmbedBuilder Embed(string title) =>
        new EmbedBuilder()
            .WithTitle(AiQuizFormatter.Truncate(title, EmbedBuilder.MaxTitleLength))
            .WithColor(StatisticsColor);

    private static EmbedBuilder AddMiddleHalf(EmbedBuilder embed, int numFigures, double from, double to, string what)
    {
        var median = $"Median: half of the {what} are above it, half below.";
        return numFigures < MinFiguresForMiddleHalf
            ? embed.WithFooter(median)
            : embed
                .AddField("Middle half", $"{from.ToString("N0", Invariant)} – {Xp(to)}", inline: true)
                .WithFooter($"{median}\nMiddle half: the usual range, without the lowest and the highest quarter of the {what}.");
    }

    private static string LastChecks(int checks) => checks == 1 ? "last weekly check" : $"last {Number(checks)} weekly checks";

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Number(count)} {noun}s";

    private static string Number(int value) => value.ToString("N0", Invariant);

    private static string Xp(double value) => $"{value.ToString("N0", Invariant)} XP";
}
