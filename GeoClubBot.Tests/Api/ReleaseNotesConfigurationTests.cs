using System.ComponentModel.DataAnnotations;
using Configuration;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace GeoClubBot.Tests.Api;

/// <summary>The release notes' settings (#573): off by default, and both channels needed once on.</summary>
public sealed class ReleaseNotesConfigurationTests
{
    [Fact]
    public void The_shipped_settings_are_valid_and_off()
    {
        var settings = ShippedSettings();

        Validate(settings).Should().BeEmpty();
        settings.Enabled.Should().BeFalse();
        settings.Schedule.Should().Be("0 0/30 * ? * * *");
        settings.PlainDraftAfterHours.Should().Be(24);
        settings.GitHubRepository.Should().Be("efibs/GeoClubBot");
        settings.Title.Should().Be("🆕 What's new in version {version}");
        settings.Ai.Should().BeEquivalentTo(new ReleaseNotesAiConfiguration());
    }

    [Fact]
    public void Turned_on_it_needs_both_channels()
    {
        var settings = new ReleaseNotesConfiguration { Schedule = "0 0/30 * ? * * *", Enabled = true };

        Validate(settings).Should().BeEquivalentTo(
            "ChannelId is required while release notes are enabled.",
            "DraftChannelId is required while release notes are enabled.");
    }

    [Theory]
    [InlineData("efibs")]
    [InlineData("https://github.com/efibs/GeoClubBot")]
    [InlineData("efibs/Geo Club Bot")]
    public void The_repository_is_owner_and_name(string repository)
    {
        var settings = new ReleaseNotesConfiguration { Schedule = "0 0/30 * ? * * *", GitHubRepository = repository };

        Validate(settings).Should().Equal("GitHubRepository must be written as owner/name.");
    }

    [Fact]
    public void The_title_must_fit_an_embed_title_with_the_version_in_it()
    {
        var settings = new ReleaseNotesConfiguration { Schedule = "0 0/30 * ? * * *", Title = new string('a', 250) + "{version}" };

        Validate(settings).Should().Equal("Title must fit Discord's 256 characters for an embed title.");
    }

    [Theory]
    [InlineData(4, 8000, "Ai:TimeoutSeconds must be between 5 and 600.")]
    [InlineData(90, 100, "Ai:MaxReplyTokens must be between 500 and 64000.")]
    public void The_ai_limits_are_checked(int timeoutSeconds, int maxReplyTokens, string expected)
    {
        var settings = new ReleaseNotesConfiguration
        {
            Schedule = "0 0/30 * ? * * *",
            Ai = new ReleaseNotesAiConfiguration { TimeoutSeconds = timeoutSeconds, MaxReplyTokens = maxReplyTokens }
        };

        Validate(settings).Should().Equal(expected);
    }

    [Theory]
    [InlineData(0, 24_000, "Ai:MaxRequestsPerAttempt must be between 1 and 10.")]
    [InlineData(3, 100, "Ai:MaxChangeCharacters must be between 5000 and 200000.")]
    public void The_requests_and_the_prompt_are_bounded(int maxRequests, int maxChangeCharacters, string expected)
    {
        var settings = new ReleaseNotesConfiguration
        {
            Schedule = "0 0/30 * ? * * *",
            Ai = new ReleaseNotesAiConfiguration { MaxRequestsPerAttempt = maxRequests, MaxChangeCharacters = maxChangeCharacters }
        };

        Validate(settings).Should().Equal(expected);
    }

    private static ReleaseNotesConfiguration ShippedSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GeoClubBot.sln")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the solution root should be discoverable from the test run");

        var section = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(directory!.FullName, "GeoClubBot.API", "appsettings.json"))
            .Build()
            .GetSection(ReleaseNotesConfiguration.SectionName);
        section.Exists().Should().BeTrue();

        return section.Get<ReleaseNotesConfiguration>()!;
    }

    private static IEnumerable<string> Validate(ReleaseNotesConfiguration settings)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(settings, new ValidationContext(settings), results, validateAllProperties: true);

        return results.Select(result => result.ErrorMessage ?? string.Empty);
    }
}
