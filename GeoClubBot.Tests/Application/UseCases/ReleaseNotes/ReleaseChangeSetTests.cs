using FluentAssertions;
using UseCases.OutputPorts.Releases;
using UseCases.UseCases.ReleaseNotes;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>Dependency updates are only counted, and the release's own pull request is no change at all (#573).</summary>
public sealed class ReleaseChangeSetTests
{
    [Fact]
    public void Counts_dependency_updates_and_drops_the_release_pull_request()
    {
        var set = ReleaseChangeSet.From(
        [
            Change(556, "Count only a member's current membership in averages and statistics (#554)"),
            Change(561, "Bump CsCheck from 5.0.1 to 5.0.2", author: "dependabot[bot]", bot: true, labels: ["dependencies", ".NET"]),
            Change(560, "Bump the actions group with 2 updates", author: "dependabot[bot]", bot: true),
            Change(563, "Bump Quartz from 4.8.1 to 4.9.2", labels: ["dependencies"]),
            Change(564, "chore(deps): Bump Refit", author: "someone"),
            Change(572, "Release 0.26.2"),
            Change(null, "Fix a typo in the manual")
        ]);

        set.Changes.Select(change => change.Title).Should().Equal(
            "Count only a member's current membership in averages and statistics (#554)",
            "Fix a typo in the manual");
        set.DependencyUpdates.Should().Be(4);
        set.IsEmpty.Should().BeFalse();
    }

    [Theory]
    [InlineData("renovate[bot]", true, "Update dependency Quartz to v5", true)]
    [InlineData("someone[bot]", true, "Sync translations", false)]
    [InlineData("efibs", false, "Bumpy road: smoother maps", false)]
    [InlineData("efibs", false, "Bump SkiaSharp and SkiaSharp.NativeAssets.Linux from 4.157.0 to 4.159.0", true)]
    public void Tells_a_dependency_update(string author, bool bot, string title, bool expected)
    {
        ReleaseChangeSet.IsDependencyUpdate(Change(1, title, author, bot)).Should().Be(expected);
    }

    [Theory]
    [InlineData("Release 0.26.2", true)]
    [InlineData("Release v1.0.0-rc.1", true)]
    [InlineData("Release notes for members (#573)", false)]
    public void Tells_the_release_pull_request(string title, bool expected)
    {
        ReleaseChangeSet.IsRelease(Change(1, title)).Should().Be(expected);
    }

    [Fact]
    public void Is_empty_without_changes_or_updates()
    {
        ReleaseChangeSet.From([Change(572, "Release 0.26.2")]).IsEmpty.Should().BeTrue();
    }

    private static ReleaseChange Change(int? number, string title, string author = "efibs", bool bot = false, string[]? labels = null) =>
        new(number, title, null, author, bot, labels ?? [], []);
}
