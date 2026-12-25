using System.Text;
using Discord;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AI;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using Xunit;
using static VerifyXunit.Verifier;

namespace GeoClubBot.Tests.Discord;

/// <summary><c>/ai status</c>: members see whether they can ask and what is left; admins the technical part too.</summary>
public sealed class AiStatusFormatterTests
{
    // Fixed so the timestamps in the snapshots stay deterministic.
    private static readonly DateTimeOffset Reset = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public Task BuildMemberEmbed_SaysWhatIsLeft_AndWhenItResets() =>
        Verify(Render(AiStatusFormatter.BuildMemberEmbed(Allowance(used: 14, answered: 2), guidesReadable: true)));

    [Fact]
    public Task BuildTechnicalEmbed_ShowsWhatAnAdministratorNeeds() =>
        Verify(Render(AiStatusFormatter.BuildTechnicalEmbed(
            new AiCatalogStatus(21, 6, Reset.AddHours(-3), AiCatalogSource.Live,
                [.. Enumerable.Range(1, 10).Select(index => $"test/unfit-{index}")]),
            ["test/first", "test/second"],
            indexedChunks: 12345,
            new KnowledgeSourceCounts(Total: 10, Pending: 1, Ingested: 7, Failed: 1, Skipped: 1),
            new ImageRelayReachability(ImageRelayReachabilityStatus.Reachable, "https://host.example", "answered in 85 ms"))));

    [Fact]
    public Task BuildTechnicalEmbed_StillRenders_WhenNothingCanBeRead() =>
        Verify(Render(AiStatusFormatter.BuildTechnicalEmbed(
            new AiCatalogStatus(0, 0, null, AiCatalogSource.None, []), chain: null, indexedChunks: null, sources: null, pictureLinks: null)));

    [Theory]
    [InlineData(43, "🟢")] // Two left: exactly what a question claims up front.
    [InlineData(44, "🟠 I'm out of free AI requests")]
    [InlineData(45, "🟠 I'm out of free AI requests")]
    public void BuildMemberEmbed_SaysItIsOut_WhenTheRestCannotPayForAQuestion(int used, string expected)
    {
        AiStatusFormatter.BuildMemberEmbed(Allowance(used, answered: 0), guidesReadable: true)
            .Description.Should().StartWith(expected);
    }

    [Fact]
    public void BuildMemberEmbed_NeverShowsLessThanNothingLeft()
    {
        var embed = AiStatusFormatter.BuildMemberEmbed(Allowance(used: 60, answered: 0), guidesReadable: true);

        embed.Fields[0].Value.Should().StartWith("**0** of **45**");
    }

    [Fact]
    public void BuildMemberEmbed_SaysTheMemberReachedTheirLimit()
    {
        AiStatusFormatter.BuildMemberEmbed(Allowance(used: 14, answered: 6), guidesReadable: true)
            .Description.Should().Contain("you've reached your hourly limit");
    }

    [Fact]
    public void BuildMemberEmbed_LeavesOutTheHourlyLimit_WhenThereIsNone()
    {
        var embed = AiStatusFormatter.BuildMemberEmbed(
            new AiAllowance(45, 14, Reset, AnswersPerHour: 0, MemberAnswersLastHour: null), guidesReadable: true);

        embed.Description.Should().StartWith("🟢");
        embed.Fields.Should().ContainSingle();
    }

    [Fact]
    public void BuildMemberEmbed_SaysSo_WhenTheNumbersCannotBeRead()
    {
        var embed = AiStatusFormatter.BuildMemberEmbed(Allowance(used: null, answered: null), guidesReadable: true);

        embed.Fields[0].Value.Should().StartWith("I can't read today's allowance right now. Resets <t:");
        embed.Fields[1].Value.Should().Contain("At most **6** answers an hour").And.Contain("can't read");
    }

    [Fact]
    public void BuildMemberEmbed_SaysQuestionsCannotBeAnswered_WhenTheGuidesAreUnreachable()
    {
        AiStatusFormatter.BuildMemberEmbed(Allowance(used: 14, answered: 0), guidesReadable: false)
            .Description.Should().StartWith("🔴");
    }

    [Fact]
    public void BuildSwitchedOffEmbed_NamesTheSettingToAdministratorsOnly()
    {
        AiStatusFormatter.BuildSwitchedOffEmbed(isAdmin: false).Description.Should().Contain("switched off").And.NotContain("AI:Active");
        AiStatusFormatter.BuildSwitchedOffEmbed(isAdmin: true).Description.Should().Contain("`AI:Active`");
    }

    private static AiAllowance Allowance(int? used, int? answered) => new(45, used, Reset, AnswersPerHour: 6, answered);

    private static string Render(Embed embed)
    {
        var builder = new StringBuilder().AppendLine(embed.Title).AppendLine(embed.Description);
        foreach (var field in embed.Fields)
        {
            builder.AppendLine($"[{field.Name}] {field.Value}");
        }

        return builder.ToString();
    }
}
