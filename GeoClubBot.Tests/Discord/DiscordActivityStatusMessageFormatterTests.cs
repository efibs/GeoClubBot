using Discord;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.OutputAdapters;
using UseCases.OutputPorts.Notifications;
using Xunit;
using static VerifyXunit.Verifier;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// The formatter produces multi-line Discord messages. Asserting the whole rendered report via Verify
/// snapshots — rather than a handful of <c>Contain</c> checks — makes the exact output reviewable, so
/// any wording or spacing change shows up as a diff.
/// The committed expectations live in the <c>*.verified.txt</c> files beside this one.
/// </summary>
public sealed class DiscordActivityStatusMessageFormatterTests
{
    private const string Requirements = "streak 6 · club missions 2";

    private readonly DiscordActivityStatusMessageFormatter _formatter = new();

    private static ActivityRequirementResult Streak(int actual, int target = 6) =>
        new(ClubXpActivityKind.DailyChallengeOrDuel, actual, target, 6);

    private static ActivityRequirementResult Missions(int actual, int target = 2) =>
        new(ClubXpActivityKind.BoardMission, actual, target, 2);

    private static ClubMemberActivityStatus Struck(string nickname, int strikes, ulong? discordUserId = null, string? reason = null, int limit = 2) =>
        new(nickname, $"user-{nickname}", TargetAchieved: false, XpSinceLastUpdate: 140,
            NumStrikes: strikes, IsOutOfStrikes: strikes > limit, IndividualTarget: 0, IndividualTargetReason: reason,
            RuleXp: 120, Requirements: [Streak(5), Missions(1)], DiscordUserId: discordUserId);

    private static ClubMemberActivityStatus Passed(string nickname, ulong? discordUserId = null, string? reason = null) =>
        new(nickname, $"user-{nickname}", TargetAchieved: true, XpSinceLastUpdate: 90,
            NumStrikes: 0, IsOutOfStrikes: false, IndividualTarget: 0, IndividualTargetReason: reason,
            RuleXp: 90, Requirements: [Streak(4, target: 4), Missions(1, target: 1)], DiscordUserId: discordUserId);

    private static string Render(IEnumerable<ActivityReportMessage> messages) =>
        string.Join("\n\n=== next message ===\n\n", messages.Select(m => $"{m.Text}\n\n[notifies: {string.Join(", ", m.MentionedUserIds)}]"));

    [Fact]
    public Task FormatStatusUpdate_GroupsTheMembers_AndNotifiesOnlyLinkedOnesWithAStrike() =>
        Verify(Render(_formatter.FormatStatusUpdate(
            [
                Struck("Alice", 1, discordUserId: 1),
                Struck("Bob", 3, discordUserId: 2),
                Struck("Unlinked_Ursula", 2),
                Struck("Carol", 1, discordUserId: 3, reason: "Excused"),
                Passed("Dave", discordUserId: 4, reason: "New member"),
                Passed("Mallory", discordUserId: 5)
            ],
            "Test_Club", Requirements, maxNumStrikes: 2)));

    [Fact]
    public Task FormatStatusUpdate_WhenEveryonePassed_SaysSo() =>
        Verify(Render(_formatter.FormatStatusUpdate([Passed("Dave", discordUserId: 4)], "TestClub", Requirements, maxNumStrikes: 2)));

    [Fact]
    public void FormatStatusUpdate_FallsBackToXp_WhenNoRequirementsWereEvaluated()
    {
        var erin = new ClubMemberActivityStatus("Erin", "user-5", TargetAchieved: false, XpSinceLastUpdate: 30,
            NumStrikes: 1, IsOutOfStrikes: false, IndividualTarget: 100, IndividualTargetReason: null);

        Single(_formatter.FormatStatusUpdate([erin], "TestClub", "100 XP", maxNumStrikes: 1)).Text
            .Should().Contain("- **Erin** got only 30 XP · **1 of 1 strike**");
    }

    [Fact]
    public void FormatStatusUpdate_CountsASingleStrikeInTheSingular_WhenNoneIsAllowed() =>
        Single(_formatter.FormatStatusUpdate([Struck("Bob", 1, limit: 0)], "TestClub", Requirements, maxNumStrikes: 0)).Text
            .Should().Contain("**1 strike**, only 0 allowed");

    [Fact]
    public void FormatStatusUpdate_ListsTheMostStrikesFirst_ThenTheLeastXp()
    {
        var text = Single(_formatter.FormatStatusUpdate(
            [Struck("OneStrike", 1), Struck("MoreXp", 2) with { RuleXp = 50 }, Struck("LessXp", 2) with { RuleXp = 10 }],
            "TestClub", Requirements, maxNumStrikes: 3)).Text;

        new[] { "LessXp", "MoreXp", "OneStrike" }.Select(n => text.IndexOf(n, StringComparison.Ordinal))
            .Should().BeInAscendingOrder().And.NotContain(-1);
    }

    [Fact]
    public void FormatStatusUpdate_NeverNotifiesThroughANickname()
    {
        var message = Single(_formatter.FormatStatusUpdate(
            [Struck("<@99> @everyone *x*", 1, discordUserId: 1)], "TestClub", Requirements, maxNumStrikes: 2));

        message.Text.Should().Contain(@"**\<@99> @everyone \*x\*** (<@1>)");
        message.MentionedUserIds.Should().Equal(1UL);
    }

    [Fact]
    public void FormatStatusUpdate_SplitsALongReport_KeepingEveryEntryAndMentionWhole()
    {
        const ulong firstId = 100_000_000_000_000_000;
        var statuses = Enumerable.Range(0, 150)
            .Select(i => Struck($"Member{i:000}", i % 4, discordUserId: firstId + (ulong)i, reason: "New member, Excused"))
            .ToList();

        var messages = _formatter.FormatStatusUpdate(statuses, "TestClub", Requirements, maxNumStrikes: 2);

        messages.Should().HaveCountGreaterThan(1)
            .And.OnlyContain(m => m.Text.Length <= DiscordConfig.MaxMessageSize);
        messages.SelectMany(m => m.MentionedUserIds).Should().BeEquivalentTo(statuses.Select(s => s.DiscordUserId!.Value));
        foreach (var message in messages)
        {
            message.MentionedUserIds.Should().OnlyContain(id => message.Text.Contains($"<@{id}>"));
        }

        // Once with the strike, once with the individual target.
        var lines = messages.SelectMany(m => m.Text.Split('\n')).ToList();
        statuses.Should().OnlyContain(s => lines.Count(l => l.StartsWith($"- **{s.Nickname}** ")) == 2);
    }

    [Fact]
    public Task FormatAverageXpSummary_RendersTopAndBottom() =>
        Verify(Render(_formatter.FormatAverageXpSummary(
            [new("Eve", AverageXp: 220.5, JoinedAt: DateTimeOffset.UnixEpoch)],
            [new("Frank_1", AverageXp: 30.0, JoinedAt: DateTimeOffset.UnixEpoch)],
            historyDepth: 4)));

    [Fact]
    public void FormatAverageXpSummary_IsEmpty_WhenNoMembers() =>
        _formatter.FormatAverageXpSummary([], [], historyDepth: 4).Should().BeEmpty();

    [Fact]
    public void FormatAverageXpSummary_SplitsALongList()
    {
        var members = Enumerable.Range(0, 100)
            .Select(i => new ClubMemberAverageXp($"Member{i:000}", i, DateTimeOffset.UnixEpoch)).ToList();

        var messages = _formatter.FormatAverageXpSummary(members, members, historyDepth: 1);

        messages.Should().HaveCountGreaterThan(1).And.OnlyContain(m => m.Text.Length <= DiscordConfig.MaxMessageSize);
        messages[0].Text.Should().Contain("(last weekly check)");
        messages.SelectMany(m => m.Text.Split('\n')).Count(l => l.EndsWith(" XP")).Should().Be(200);
    }

    [Fact]
    public Task FormatMissionCompletionSummary_RendersSlowestAndUnfinished()
    {
        var slowest = new List<ClubMemberMissionCompletion>
        {
            new("Grace", "u-1", new MissionCompletionTimes(3, TimeSpan.FromHours(51), 0, null)),
            new("Heidi", "u-2", new MissionCompletionTimes(1, TimeSpan.FromMinutes(95), 1, null)),
        };
        var unfinished = new List<ClubMemberMissionCompletion>
        {
            new("Heidi", "u-2", new MissionCompletionTimes(1, TimeSpan.FromMinutes(95), 1, null)),
            new("Ivan", "u-3", new MissionCompletionTimes(0, null, 0, TimeSpan.FromHours(26))),
        };

        return Verify(Render(_formatter.FormatMissionCompletionSummary(slowest, unfinished, TimeSpan.FromDays(14))));
    }

    [Fact]
    public void FormatMissionCompletionSummary_IsEmpty_WhenNoMembers() =>
        _formatter.FormatMissionCompletionSummary([], [], TimeSpan.FromDays(14)).Should().BeEmpty();

    private static ActivityReportMessage Single(IReadOnlyList<ActivityReportMessage> messages) =>
        messages.Should().ContainSingle().Subject;
}
