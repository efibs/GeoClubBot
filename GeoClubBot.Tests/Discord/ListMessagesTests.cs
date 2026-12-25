using Discord;
using FluentAssertions;
using GeoClubBot.Discord.Services;
using NSubstitute;

namespace GeoClubBot.Tests.Discord;

public sealed class ListMessagesTests
{
    [Fact]
    public void Split_KeepsAShortListInOneMessage()
    {
        ListMessages.Split([new ListSection("Excuses:", ["* a", "* b"])])
            .Should().Equal("Excuses:\n* a\n* b");
    }

    [Fact]
    public void Split_SeparatesSectionsByABlankLine_AndLeavesOutEmptyOnes()
    {
        ListMessages.Split([new ListSection("None", []), new ListSection("One", ["* a"]), new ListSection("Two", ["* b"])])
            .Should().Equal("One\n* a\n\nTwo\n* b");
    }

    [Fact]
    public void Split_ReturnsNothing_WhenThereAreNoEntries()
    {
        ListMessages.Split([new ListSection("None", [])]).Should().BeEmpty();
    }

    [Fact]
    public void Split_EndsMessagesBetweenEntries_AndLosesNone()
    {
        var entries = Enumerable.Range(1, 200).Select(i => $"{i}. Member {i} — {i * 10}XP").ToList();

        var messages = ListMessages.Split([new ListSection("Leaderboard:", entries)]);

        messages.Should().HaveCountGreaterThan(1).And.OnlyContain(m => m.Length <= DiscordConfig.MaxMessageSize);
        messages.SelectMany(m => m.Split('\n')).Should().Equal(["Leaderboard:", .. entries]);
    }

    [Fact]
    public void Split_FillsAMessageToExactlyTheLimit()
    {
        var section = new ListSection("H", ["12345", "123"]);

        ListMessages.Split([section], limit: 11).Should().Equal("H\n12345\n123");
        ListMessages.Split([section], limit: 10).Should().Equal("H\n12345", "123");
    }

    [Fact]
    public void Split_KeepsAnEntryOfSeveralLinesWhole()
    {
        const string block = "```\nx\ny\n```";

        ListMessages.Split([new ListSection("H", ["12345", block])], limit: 12).Should().Equal("H\n12345", block);
    }

    [Fact]
    public void Split_NeverLeavesAHeadingWithoutItsFirstEntry()
    {
        ListMessages.Split([new ListSection("One", ["1234"]), new ListSection("Two", ["5678"])], limit: 14)
            .Should().Equal("One\n1234", "Two\n5678");
    }

    [Fact]
    public void Split_CutsAnEntryTooLongForAnyMessage_WithoutPartingAnEmoji()
    {
        var messages = ListMessages.Split([new ListSection("H", ["123😀567", "end"])], limit: 4);

        messages.Should().Equal("H", "123", "😀56", "7", "end");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendPrivateList_SendsEveryPartPrivately(bool deferred)
    {
        var sent = new List<(string Kind, string Text, bool Ephemeral)>();
        var interaction = Substitute.For<IDiscordInteraction>();
        var responded = deferred;
        interaction.HasResponded.Returns(_ => responded);
        interaction.WhenForAnyArgs(i => i.RespondAsync()).Do(call =>
        {
            responded = true;
            sent.Add(("respond", call.ArgAt<string>(0), call.ArgAt<bool>(3)));
        });
        interaction.WhenForAnyArgs(i => i.FollowupAsync()).Do(call =>
            sent.Add(("followup", call.ArgAt<string>(0), call.ArgAt<bool>(3))));
        var section = new ListSection("Strikes:", [.. Enumerable.Range(1, 5).Select(i => new string((char)('a' + i), 900))]);

        await interaction.SendPrivateListAsync(section);

        sent.Select(s => s.Text).Should().Equal(ListMessages.Split([section]));
        sent.Select(s => s.Kind).Should().Equal(deferred ? "followup" : "respond", "followup", "followup");
        sent.Should().OnlyContain(s => s.Ephemeral);
    }
}
