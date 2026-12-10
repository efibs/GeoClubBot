using FluentAssertions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Releases;
using UseCases.UseCases.ReleaseNotes;
using Xunit;
using static VerifyXunit.Verifier;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>What the AI is given to write release notes from, and what is made of its reply (#573).</summary>
public sealed class ReleaseNotesPromptTests
{
    [Fact]
    public Task The_prompt_gives_the_issues_first_and_only_counts_dependency_updates()
    {
        var request = new ReleaseNotesRequest("0.26.1", "0.26.2", ReleaseChangeSet.From(
            [
                new ReleaseChange(570, "Tell members why a command failed instead of only logging it (#568)",
                    """
                    Closes #568.

                    ## Problem
                    `/activity excuse add` with a start date more than 5 years back failed with no useful message.

                    ## Tests
                    - `InteractionFailureReplyTests` (unit)
                    """,
                    "efibs", false, [],
                    [new ReleaseIssue(568, "Bad validation error message",
                        "I tried to add an excuse longer than 5 years ago. It just said internal server error.")]),
                new ReleaseChange(563, "Bump Quartz from 4.8.1 to 4.9.2", null, "dependabot[bot]", true, ["dependencies"], []),
                new ReleaseChange(null, "Fix a typo in the manual", "Spotted by a member.", "efibs", false, [], [])
            ]),
            new BotFeatureOverview(
                [new BotCommandSummary("activity excuse add", true), new BotCommandSummary("random country", false)],
                [new BotFeatureSummary("Country challenges", "Themed weekday challenges with a leaderboard.")]));

        var messages = ReleaseNotesPrompt.BuildMessages(request);

        messages.Should().HaveCount(2);
        messages[0].Role.Should().Be(AiChatRole.System);
        messages[0].ToPlainText().Should().Be(ReleaseNotesPrompt.SystemPrompt);
        messages[1].Role.Should().Be(AiChatRole.User);
        return Verify(messages[1].ToPlainText());
    }

    [Fact]
    public void A_release_with_many_changes_gives_each_a_share_of_the_room()
    {
        var longBody = string.Join(' ', Enumerable.Repeat("words", 2_000));
        var changes = Enumerable.Range(1, 80)
            .Select(i => new ReleaseChange(i, $"Change {i}", longBody, "efibs", false, [],
                [new ReleaseIssue(1000 + i, $"Issue {i}", longBody)]))
            .ToList();

        var text = ReleaseNotesPrompt.BuildUserText(new ReleaseNotesRequest("0.1.0", "0.2.0", ReleaseChangeSet.From(changes), BotFeatureOverview.Empty));

        text.Length.Should().BeLessThan(ReleaseNotesPrompt.MaxChangeCharacters + 10_000);
        text.Should().Contain("### Change 80: Change 80");
    }

    [Theory]
    [InlineData("Tell members why a command failed instead of only logging it (#568) (#570)", "Tell members why a command failed instead of only logging it")]
    [InlineData("Add /random draws (#2)", "Add /random draws")]
    [InlineData("No numbers here", "No numbers here")]
    [InlineData("Have a vision model check the clue of the day and explain it (#555).", "Have a vision model check the clue of the day and explain it.")]
    public void Cleans_titles_of_their_numbers(string title, string expected)
    {
        ReleaseNotesPrompt.CleanTitle(title).Should().Be(expected);
    }

    [Fact]
    public void Reads_the_form_asked_for()
    {
        var content = ReleaseNotesPrompt.Parse("""
            INTRO: This update brings random draws for game nights and a smarter clue of the day!
            NEW:
            - /random country draws a country, and /random teams splits members into teams.
            IMPROVED:
            - The clue of the day is checked first
              and comes with a short explanation.
            FIXED:
            - none
            BEHIND THE SCENES:
            - Updated dependencies and made small technical improvements.
            """);

        content.Should().BeEquivalentTo(new ReleaseNotesContent(
            "This update brings random draws for game nights and a smarter clue of the day!",
            ["/random country draws a country, and /random teams splits members into teams."],
            ["The clue of the day is checked first and comes with a short explanation."],
            [],
            ["Updated dependencies and made small technical improvements."]));
    }

    [Fact]
    public void Reads_the_form_however_the_model_dressed_it_up()
    {
        var content = ReleaseNotesPrompt.Parse("""
            <think>The user wants notes.</think>
            ```
            **Intro:**
            Lots of fixes this time.
            ### ✨ New
            * New command for the quiz scores
            **Improved:** Faster answers from the AI.
            ## 🐛 Fixed
            1. Excuses older than five years now say why they fail. Ask @everyone in [the docs](https://example.com) or <@123>.
            ### Behind-the-scenes
            • Updated dependencies.
            ```
            """);

        content.Should().NotBeNull();
        content!.Intro.Should().Be("Lots of fixes this time.");
        content.New.Should().Equal("New command for the quiz scores");
        content.Improved.Should().Equal("Faster answers from the AI.");
        content.Fixed.Should().Equal("Excuses older than five years now say why they fail. Ask everyone in the docs or .");
        content.BehindTheScenes.Should().Equal("Updated dependencies.");
    }

    [Fact]
    public void An_item_starting_with_a_heading_word_is_no_heading()
    {
        var content = ReleaseNotesPrompt.Parse("""
            INTRO: Hello.
            NEW:
            New command for the quiz scores.
            Fixed panel colours look nicer
            """);

        content!.New.Should().Equal("New command for the quiz scores. Fixed panel colours look nicer");
        content.Fixed.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("I cannot help with that.")]
    [InlineData("INTRO: Nothing to see.\nNEW:\n- none\nFIXED:\n- n/a")]
    public void Refuses_a_reply_with_no_item(string? reply)
    {
        ReleaseNotesPrompt.Parse(reply).Should().BeNull();
    }

    [Fact]
    public void Accepts_notes_without_an_intro()
    {
        var content = ReleaseNotesPrompt.Parse("FIXED:\n- Reminders arrive on time again.");

        content!.Intro.Should().BeNull();
        content.Fixed.Should().Equal("Reminders arrive on time again.");
    }

    [Fact]
    public void Cuts_an_overlong_item()
    {
        var content = ReleaseNotesPrompt.Parse("NEW:\n- " + string.Join(' ', Enumerable.Repeat("long", 200)));

        content!.New.Single().Length.Should().BeLessThanOrEqualTo(ReleaseNotesPrompt.MaxItemLength);
        content.New.Single().Should().EndWith("…");
    }
}
