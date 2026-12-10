using FluentAssertions;
using UseCases.OutputPorts.Releases;
using UseCases.UseCases.ReleaseNotes;
using Xunit;
using static VerifyXunit.Verifier;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>The notes' text as members read it and admins edit it (#573).</summary>
public sealed class ReleaseNotesTextTests
{
    [Fact]
    public Task Renders_the_intro_and_the_sections_that_have_items()
    {
        var text = ReleaseNotesText.Render(new ReleaseNotesContent(
                "This update brings random draws for game nights and a smarter clue of the day!",
                ["/random draws countries, numbers, dice, members and teams."],
                ["The clue of the day is checked by AI first and comes with a short explanation."],
                [],
                ["Updated dependencies and made small technical improvements."]),
            dependencyUpdates: 6);

        return Verify(text);
    }

    [Fact]
    public void Gives_dependency_updates_their_line_when_the_ai_did_not()
    {
        var text = ReleaseNotesText.Render(new ReleaseNotesContent(null, [], [], ["Reminders arrive on time again."], []), dependencyUpdates: 2);

        text.Should().StartWith(ReleaseNotesText.DefaultIntro)
            .And.EndWith($"{ReleaseNotesText.BehindTheScenesHeading}\n- {ReleaseNotesText.DependencyLine}");
    }

    [Fact]
    public Task Lists_the_titles_when_the_ai_could_not_write_them()
    {
        var text = ReleaseNotesText.TitleList(ReleaseChangeSet.From(
        [
            new ReleaseChange(570, "tell members why a command failed instead of only logging it (#568)", null, "efibs", false, [], []),
            new ReleaseChange(559, "Have a vision model check the clue of the day and explain it (#555).", null, "efibs", false, [], []),
            new ReleaseChange(563, "Bump Quartz from 4.8.1 to 4.9.2", null, "dependabot[bot]", true, [], []),
            new ReleaseChange(565, "Bump Refit and Refit.HttpClientFactory", null, "dependabot[bot]", true, [], [])
        ]));

        return Verify(text);
    }

    [Theory]
    [InlineData(0, "This update brings small technical improvements behind the scenes.")]
    [InlineData(1, "This update keeps the bot up to date behind the scenes.\n\n### 📦 Behind the scenes\n- Updated a dependency.")]
    [InlineData(3, "This update keeps the bot up to date behind the scenes.\n\n### 📦 Behind the scenes\n- Updated dependencies (3 updates).")]
    public void Says_so_when_only_dependencies_changed(int updates, string expected)
    {
        var changes = Enumerable.Range(1, updates)
            .Select(i => new ReleaseChange(i, $"Bump Package{i}", null, "dependabot[bot]", true, [], []))
            .ToList();

        ReleaseNotesText.TitleList(ReleaseChangeSet.From(changes)).Should().Be(expected);
    }

    [Fact]
    public void Fits_the_limit_by_dropping_the_least_important_items_first()
    {
        var item = string.Join(' ', Enumerable.Repeat("word", 50));
        var many = Enumerable.Repeat(item, 30).ToList();

        var text = ReleaseNotesText.Render(new ReleaseNotesContent("Intro.", ["Big new thing."], many, many, many), dependencyUpdates: 0);

        text.Length.Should().BeLessThanOrEqualTo(ReleaseNotesText.MaxLength);
        text.Should().Contain("- Big new thing.").And.MatchRegex(@"-# …and \d+ more changes\.$");
    }
}
