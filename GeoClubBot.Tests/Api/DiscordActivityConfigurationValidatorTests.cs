using Configuration;
using FluentAssertions;
using Xunit;

namespace GeoClubBot.Tests.Api;

public sealed class DiscordActivityConfigurationValidatorTests
{
    private static GuideConfiguration Guide(string key = "example", string name = "Example guide", string baseUrl = "http://guide:8080") =>
        new() { Key = key, Name = name, BaseUrl = baseUrl };

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(params GuideConfiguration[] guides) =>
        new DiscordActivityConfigurationValidator().Validate(null, new DiscordActivityConfiguration { Guides = [.. guides] });

    [Fact]
    public void Passes_without_guides_and_without_credentials() => Validate().Succeeded.Should().BeTrue();

    [Fact]
    public void Passes_with_several_guides() =>
        Validate(Guide(), Guide("second-2", baseUrl: "https://guide.example/base")).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("Upper")]
    [InlineData("a/b")]
    [InlineData("-a")]
    [InlineData("a\n")]
    public void Fails_on_a_key_that_cannot_stand_in_an_address(string key) =>
        Validate(Guide(key)).FailureMessage.Should().Contain("DiscordActivity:Guides:0:Key");

    [Fact]
    public void Fails_on_two_guides_with_the_same_key() =>
        Validate(Guide(), Guide()).FailureMessage.Should().Contain("DiscordActivity:Guides:1:Key");

    [Fact]
    public void Fails_without_a_name() => Validate(Guide(name: " ")).FailureMessage.Should().Contain("Guides:0:Name");

    [Theory]
    [InlineData("")]
    [InlineData("guide:8080")]
    [InlineData("/guide")]
    [InlineData("ftp://guide")]
    public void Fails_on_an_address_the_bot_cannot_call(string baseUrl) =>
        Validate(Guide(baseUrl: baseUrl)).FailureMessage.Should().Contain("Guides:0:BaseUrl");
}
