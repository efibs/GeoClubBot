using FluentAssertions;
using UseCases.UseCases.ReleaseNotes;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>What of a pull request's or issue's description reaches the release notes' prompt (#573).</summary>
public sealed class PullRequestTextTests
{
    [Fact]
    public void Keeps_what_changed_and_drops_tests_deploy_code_and_footers()
    {
        const string body = """
            Closes #568.

            ## Problem
            `/activity excuse add` with a start date more than 5 years back failed with no useful message.

            ```
            System.InvalidOperationException: boom
            ```

            ## Changes
            - **Discord, every command:** replies privately when an interaction fails.
            ![screenshot](https://example.com/a.png)

            ## Tests
            - `InteractionFailureReplyTests` (unit)

            ## Deploy
            - The migration runs automatically.

            <!-- reviewers: look here -->
            🤖 Generated with [Claude Code](https://claude.com/claude-code)
            """;

        PullRequestText.Condense(body, 2000).Should().Be("""
            ## Problem
            `/activity excuse add` with a start date more than 5 years back failed with no useful message.

            ## Changes
            - **Discord, every command:** replies privately when an interaction fails.
            """.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Drops_an_issue_templates_unanswered_questions()
    {
        const string body = """
            **Is your feature request related to a problem? Please describe.**
            Every time a new version of the bot gets released I have to manually write release notes.

            **Describe alternatives you've considered**
            \-

            **Additional context**
            \-
            """;

        PullRequestText.Condense(body, 2000).Should().Be("""
            **Is your feature request related to a problem? Please describe.**
            Every time a new version of the bot gets released I have to manually write release notes.
            """.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Shortens_at_a_word_and_marks_the_cut()
    {
        var text = PullRequestText.Condense("one two three four five six seven eight nine ten", 20);

        text.Should().Be("one two three four…");
        text.Length.Should().BeLessThanOrEqualTo(20);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Is_empty_for_no_description(string? body)
    {
        PullRequestText.Condense(body, 100).Should().BeEmpty();
    }
}
