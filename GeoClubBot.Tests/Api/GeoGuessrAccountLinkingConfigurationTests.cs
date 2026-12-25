using System.ComponentModel.DataAnnotations;
using System.Text;
using Configuration;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace GeoClubBot.Tests.Api;

public sealed class GeoGuessrAccountLinkingConfigurationTests
{
    private const string Id = "62c353a29d0d57e7b9a3383f";

    [Fact]
    public void Admins_AreOptional()
    {
        var config = Bind("""{ "AdminChannelId": 1, "HasLinkedRoleId": 2 }""");

        config.Admins.Should().BeEmpty();
        Validate(config).Should().BeEmpty();
    }

    [Fact]
    public void Admins_AreReadByNameAndUserId()
    {
        var config = Bind($$"""
            { "AdminChannelId": 1, "HasLinkedRoleId": 2, "Admins": [ { "Name": "Ann", "GeoGuessrUserId": "{{Id}}" } ] }
            """);

        config.Admins.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "Ann", GeoGuessrUserId = Id });
        Validate(config).Should().BeEmpty();
    }

    [Theory]
    [InlineData("", Id, "GeoGuessrAccountLinking:Admins:0:Name")]
    [InlineData("Ann", "", "GeoGuessrAccountLinking:Admins:0:GeoGuessrUserId")]
    [InlineData("Ann", "https://www.geoguessr.com/user/" + Id, "GeoGuessrAccountLinking:Admins:0:GeoGuessrUserId")]
    public void AnAdminMembersCouldNotReach_IsRefused(string name, string userId, string setting)
    {
        var config = Bind("""{ "AdminChannelId": 1, "HasLinkedRoleId": 2 }""");
        config.Admins.Add(new AccountLinkingAdmin { Name = name, GeoGuessrUserId = userId });

        Validate(config).Should().ContainSingle().Which.ErrorMessage.Should().StartWith(setting);
    }

    private static GeoGuessrAccountLinkingConfiguration Bind(string json) =>
        new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            .Build()
            .Get<GeoGuessrAccountLinkingConfiguration>()!;

    private static List<ValidationResult> Validate(GeoGuessrAccountLinkingConfiguration config)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(config, new ValidationContext(config), results, validateAllProperties: true);
        return results;
    }
}
