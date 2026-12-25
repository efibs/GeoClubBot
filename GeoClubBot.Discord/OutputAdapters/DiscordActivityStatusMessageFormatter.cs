using System.Globalization;
using Entities;
using Extensions;
using GeoClubBot.Discord.Services;
using UseCases.OutputPorts.Notifications;
using UseCases.UseCases.CountryChallenges.Rendering;

namespace GeoClubBot.Discord.OutputAdapters;

/// <summary>Discord-flavoured rendering of the weekly activity report: Markdown headings and bullet lists.</summary>
public sealed class DiscordActivityStatusMessageFormatter : IActivityStatusMessageFormatter
{
    public IReadOnlyList<ActivityReportMessage> FormatStatusUpdate(
        IReadOnlyList<ClubMemberActivityStatus> statuses, string clubName, string requirements, int maxNumStrikes)
    {
        var struck = statuses
            .Where(s => !s.TargetAchieved)
            .OrderByDescending(s => s.NumStrikes)
            .ThenBy(s => s.RankingXp)
            .ToList();
        var individualTargets = statuses.Where(s => !string.IsNullOrWhiteSpace(s.IndividualTargetReason));

        List<string> summary = [$"Requirements: **{requirements}**"];
        if (struck.Count == 0)
        {
            summary.Add("✅ Everyone met the requirements!");
        }

        return ToMessages(
            [
                new ListSection($"# 📊 Weekly activity report – {Escape(clubName)}", summary),
                new ListSection("## 🚫 Out of strikes",
                    [.. struck.Where(s => s.IsOutOfStrikes).Select(s => DescribeOutOfStrikes(s, maxNumStrikes))]),
                new ListSection("## ⚠️ New strike",
                    [.. struck.Where(s => !s.IsOutOfStrikes).Select(s => DescribeNewStrike(s, maxNumStrikes))]),
                new ListSection("## 🎯 Individual targets", [.. individualTargets.Select(DescribeIndividualTarget)])
            ],
            struck.Select(s => s.DiscordUserId).OfType<ulong>());
    }

    public IReadOnlyList<ActivityReportMessage> FormatAverageXpSummary(
        IReadOnlyList<ClubMemberAverageXp> topMembers,
        IReadOnlyList<ClubMemberAverageXp> bottomMembers,
        int historyDepth)
    {
        var period = historyDepth == 1 ? "last weekly check" : Invariant($"last {historyDepth} weekly checks");

        return ToMessages(
        [
            new ListSection(Invariant($"## 🏆 Top {topMembers.Count} by average rule XP ({period})"), Ranked(topMembers, DescribeAverage)),
            new ListSection(Invariant($"## 📉 Bottom {bottomMembers.Count} by average rule XP ({period})"), Ranked(bottomMembers, DescribeAverage))
        ]);
    }

    public IReadOnlyList<ActivityReportMessage> FormatMissionCompletionSummary(
        IReadOnlyList<ClubMemberMissionCompletion> slowestMembers,
        IReadOnlyList<ClubMemberMissionCompletion> unfinishedMembers,
        TimeSpan averageWindow)
    {
        var period = $"last {averageWindow.ToReadableSpan()}";

        return ToMessages(
        [
            new ListSection(
                $"## 🐢 Slowest to finish their claimed club missions ({period})\nAverage time from claim to completion:",
                Ranked(slowestMembers, DescribeCompletion)),
            new ListSection(
                $"## ⏳ Unfinished claimed club missions ({period})",
                [.. unfinishedMembers.Select(m => $"- {Name(m.Nickname)} — {DescribeUnfinished(m.Times)}")])
        ]);
    }

    private static IReadOnlyList<ActivityReportMessage> ToMessages(
        IEnumerable<ListSection> sections, params IEnumerable<ulong> mentionable)
    {
        var userIds = mentionable.Distinct().ToList();

        // Discord takes a limited number of ids per message, so each gets only those it shows.
        return
        [
            .. ListMessages.Split(sections)
                .Select(text => new ActivityReportMessage(
                    text, [.. userIds.Where(id => text.Contains(Mention(id), StringComparison.Ordinal))]))
        ];
    }

    private static string DescribeOutOfStrikes(ClubMemberActivityStatus player, int maxNumStrikes) =>
        Invariant($"- {NameWithMention(player)} {DescribeShortfall(player)} · **{Count(player.NumStrikes, "strike")}**, only {maxNumStrikes} allowed · **needs to be kicked**");

    private static string DescribeNewStrike(ClubMemberActivityStatus player, int maxNumStrikes) =>
        Invariant($"- {NameWithMention(player)} {DescribeShortfall(player)} · **{player.NumStrikes} of {Count(maxNumStrikes, "strike")}**");

    // By name only: whoever got a strike is already mentioned above.
    private static string DescribeIndividualTarget(ClubMemberActivityStatus player) =>
        $"- {Name(player.Nickname)} — {DescribeTargets(player)} ({player.IndividualTargetReason})";

    private static string DescribeAverage(ClubMemberAverageXp member) =>
        Invariant($"{Name(member.Nickname)} — {member.AverageXp:F1} XP");

    private static string DescribeCompletion(ClubMemberMissionCompletion member) =>
        $"{Name(member.Nickname)} — {member.Times.AverageCompletionTime!.Value.ToShortDuration()} over {Count(member.Times.CompletedCount, "mission")}";

    private static string DescribeUnfinished(MissionCompletionTimes times)
    {
        var parts = new List<string>();
        if (times.AbandonedCount > 0)
        {
            parts.Add(Invariant($"{times.AbandonedCount} never finished before the board reset"));
        }

        if (times.OpenClaimAge is { } openAge)
        {
            parts.Add($"open claim held for {openAge.ToShortDuration()}");
        }

        return string.Join(" · ", parts);
    }

    private static string DescribeShortfall(ClubMemberActivityStatus player)
    {
        var shortfall = player.FailedRequirementsText is { } failed
            ? $"missed {failed}"
            : Invariant($"got only {player.RankingXp} {(player.RuleXp is null ? "XP" : "rule XP")}");

        return string.IsNullOrWhiteSpace(player.IndividualTargetReason)
            ? shortfall
            : $"{shortfall} (individual target: {player.IndividualTargetReason})";
    }

    private static string DescribeTargets(ClubMemberActivityStatus player) =>
        player.RequirementResults.Count > 0
            ? string.Join(" · ", player.RequirementResults.Select(r => Invariant($"{r.Label} {r.Target}")))
            : Invariant($"{player.IndividualTarget} rule XP");

    private static IReadOnlyList<string> Ranked<T>(IReadOnlyList<T> members, Func<T, string> describe) =>
        [.. members.Select((member, index) => Invariant($"{index + 1}. {describe(member)}"))];

    private static string NameWithMention(ClubMemberActivityStatus player) =>
        player.DiscordUserId is { } discordUserId
            ? $"{Name(player.Nickname)} ({Mention(discordUserId)})"
            : Name(player.Nickname);

    private static string Name(string nickname) => $"**{Escape(nickname)}**";

    private static string Mention(ulong discordUserId) => Invariant($"<@{discordUserId}>");

    private static string Escape(string text) => CountryChallengeMessages.EscapeMarkdown(text);

    private static string Count(int number, string noun) => Invariant($"{number} {noun}{(number == 1 ? "" : "s")}");

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
