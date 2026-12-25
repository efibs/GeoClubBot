using System.Text;
using Discord;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using Xunit;
using static VerifyXunit.Verifier;

namespace GeoClubBot.Tests.Discord;

public sealed class ActivityStatisticsFormatterTests
{
    private static readonly DateTimeOffset Since = new(2026, 3, 4, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public Task MemberEmbed_ShowsRoundedXpPerWeeklyCheck() =>
        Verify(Render(ActivityStatisticsFormatter.BuildMemberEmbed(
            new PlayerStatistics("Al_pha", Since, 23, 183.4782608, 0, 120, 180, 240, 1320))));

    [Fact]
    public Task MemberEmbed_OfOneCheck_LeavesOutTheMiddleHalf() =>
        Verify(Render(ActivityStatisticsFormatter.BuildMemberEmbed(
            new PlayerStatistics("Alpha", Since, 1, 80, 80, 80, 80, 80, 80))));

    [Fact]
    public Task MemberEmbed_WithoutHistory_SaysWhenItStarts() =>
        Verify(Render(ActivityStatisticsFormatter.BuildMemberEmbed(
            new PlayerStatistics("Alpha", Since, 0, 0, 0, 0, 0, 0, 0))));

    [Fact]
    public Task ClubEmbed_ComparesTheMembersAverages() =>
        Verify(Render(ActivityStatisticsFormatter.BuildClubEmbed(
            new ClubStatistics("Awesome Club", 41, 176.6666667, 12.5, 98.25, 170.4, 236.75, 1204.3333))));

    [Fact]
    public Task Leaderboard_RanksTheMembersByAverageRuleXp()
    {
        var section = ActivityStatisticsFormatter.BuildLeaderboard(
            "Awesome Club",
            [new ClubMemberAverageXp("Al_pha", 1220, Since), new ClubMemberAverageXp("Bravo", 176.6666667, Since)],
            checks: 4);

        return Verify(string.Join('\n', [section.Heading, .. section.Entries]));
    }

    [Theory]
    [InlineData(1, "last weekly check at most")]
    [InlineData(4, "last 4 weekly checks at most")]
    public void HistoryLine_NamesTheMemberAndTheChecks(int checks, string expected) =>
        ActivityStatisticsFormatter.DescribeHistory("Al_pha", checks)
            .Should().Contain(@"**Al\_pha**").And.Contain(expected);

    [Fact]
    public void EmptyLeaderboard_SaysHowManyChecksItTakes()
    {
        ActivityStatisticsFormatter.DescribeEmptyLeaderboard("Main", 1).Should().Contain("1 full week ").And.NotContain("smaller");
        ActivityStatisticsFormatter.DescribeEmptyLeaderboard("Main", 4).Should().Contain("4 full weeks").And.Contain("smaller");
    }

    [Fact]
    public void AVeryLongName_StaysWithinDiscordsLimits()
    {
        var name = new string('x', 400);

        var member = ActivityStatisticsFormatter.BuildMemberEmbed(
            new PlayerStatistics(name, Since, int.MaxValue, int.MaxValue, int.MinValue, int.MinValue, 0, int.MaxValue, int.MaxValue)).Build();
        var club = ActivityStatisticsFormatter.BuildClubEmbed(new ClubStatistics(name, 40, 1, 1, 1, 1, 1, 1)).Build();

        member.Title.Length.Should().BeLessThanOrEqualTo(EmbedBuilder.MaxTitleLength);
        club.Title.Length.Should().BeLessThanOrEqualTo(EmbedBuilder.MaxTitleLength);
    }

    private static string Render(EmbedBuilder builder)
    {
        var embed = builder.Build();
        var text = new StringBuilder()
            .AppendLine($"Title: {embed.Title}")
            .AppendLine($"Description: {embed.Description}");

        foreach (var field in embed.Fields)
        {
            text.AppendLine($"{field.Name}: {field.Value}");
        }

        return text.AppendLine($"Footer: {embed.Footer?.Text}").ToString();
    }
}
