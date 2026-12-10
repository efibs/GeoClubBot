using FluentAssertions;
using UseCases.UseCases.ReleaseNotes;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>Release tags read as SemVer (#573): only stable versions get notes, and the newest is found by SemVer's order.</summary>
public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("0.26.2", 0, 26, 2, null)]
    [InlineData("v1.2.3", 1, 2, 3, null)]
    [InlineData(" 10.0.11 ", 10, 0, 11, null)]
    [InlineData("0.27.0-rc.1", 0, 27, 0, "rc.1")]
    [InlineData("0.27.0+abc123", 0, 27, 0, null)]
    public void Parses_a_release_tag(string tag, int major, int minor, int patch, string? preRelease)
    {
        var version = ReleaseVersion.Parse(tag);

        version.Should().Be(new ReleaseVersion(major, minor, patch, preRelease));
        version!.IsStable.Should().Be(preRelease is null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dev-1a2b3c4")]
    [InlineData("0.26")]
    [InlineData("0.26.2.1")]
    [InlineData("0.26.x")]
    [InlineData("0.27.0-")]
    [InlineData("0.27.0-rc..1")]
    [InlineData("latest")]
    public void Refuses_what_is_no_release_tag(string? tag)
    {
        ReleaseVersion.Parse(tag).Should().BeNull();
    }

    [Fact]
    public void Orders_as_semver_does()
    {
        string[] tags = ["0.26.10", "0.26.2", "0.27.0-rc.1", "0.27.0", "0.27.0-rc.10", "0.27.0-rc.2", "0.27.0-beta", "1.0.0", "0.9.0"];

        var ordered = tags.Select(tag => ReleaseVersion.Parse(tag)!).Order().Select(version => version.ToString());

        ordered.Should().Equal("0.9.0", "0.26.2", "0.26.10", "0.27.0-beta", "0.27.0-rc.1", "0.27.0-rc.2", "0.27.0-rc.10", "0.27.0", "1.0.0");
    }

    [Fact]
    public void Compares_with_operators()
    {
        var older = ReleaseVersion.Parse("0.26.2")!;
        var newer = ReleaseVersion.Parse("0.27.0")!;

        (older < newer).Should().BeTrue();
        (newer > older).Should().BeTrue();
        (older <= ReleaseVersion.Parse("v0.26.2")!).Should().BeTrue();
        (newer >= older).Should().BeTrue();
    }
}
