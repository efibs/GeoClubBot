using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class DepartedMembersSweepFormatterTests
{
    private static readonly DepartedMember Linked = new(11, "gg-11", "Alice", null);
    private static readonly DepartedMember Requested = new(22, null, null, "req-22");

    private static string Render(DepartedMembersSweepReport report) =>
        string.Join("\n", DepartedMembersSweepFormatter.Report(report));

    [Fact]
    public void Report_SaysEveryoneIsStillThere_WhenNobodyLeft()
    {
        var text = Render(new(false, 3, [], [], [], false, 5));

        text.Should().Contain("Checked 3 members").And.Contain("Everyone is still on the server.");
    }

    [Fact]
    public void Report_ListsWhoWasUnlinked()
    {
        var text = Render(new(false, 4, [Linked, Requested], [], [], false, 5));

        text.Should().StartWith("## Members who left the server\n")
            .And.Contain("Unlinked, and their pending requests canceled:")
            .And.Contain("<@11> (11): linked to **Alice** (`gg-11`)")
            .And.Contain("<@22> (22): pending request for `req-22`");
    }

    [Fact]
    public void Report_DryRun_SaysWhatWouldHappen()
    {
        var text = Render(new(true, 4, [Linked], [], [], false, 5));

        text.Should().Contain("dry run (nothing was changed)").And.Contain("Would unlink");
    }

    [Fact]
    public void Report_StoppedByTheLimit_ExplainsHowToGoAhead()
    {
        var text = Render(new(false, 9, [Linked, Requested], [], [], true, 1));

        text.Should().Contain("stopped, nothing was changed")
            .And.Contain("more than the limit of 1")
            .And.Contain("ignore-limit: True")
            .And.Contain("Look gone:")
            .And.NotContain("Unlinked,");
    }

    [Fact]
    public void Report_NamesFailuresAndUncheckedMembers()
    {
        var text = Render(new(false, 4, [Linked], [33], [11], false, 5));

        text.Should().Contain(":x: Failed for <@11>").And.Contain("could not be asked about <@33>");
    }
}
