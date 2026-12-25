using FluentAssertions;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.GeoGuessrAccountLinking;

public sealed class GeoGuessrProfileLinkTests
{
    private const string Id = "62c353a29d0d57e7b9a3383f";

    [Theory]
    [InlineData("https://www.geoguessr.com/user/" + Id)]
    [InlineData("http://www.geoguessr.com/user/" + Id)]
    [InlineData("https://geoguessr.com/user/" + Id)]
    [InlineData("www.geoguessr.com/user/" + Id)]
    [InlineData("geoguessr.com/user/" + Id)]
    [InlineData("https://www.geoguessr.com/user/" + Id + "/")]
    [InlineData("https://www.geoguessr.com/de/user/" + Id)]
    [InlineData("https://www.geoguessr.com/pt-BR/user/" + Id + "/")]
    [InlineData("https://www.geoguessr.com/user/" + Id + "?utm_source=share&x=1")]
    [InlineData("https://www.geoguessr.com/user/" + Id + "/?x=1#top")]
    [InlineData("https://www.geoguessr.com/user/" + Id + "#top")]
    [InlineData("  https://www.geoguessr.com/user/" + Id + " \n")]
    [InlineData("<https://www.geoguessr.com/user/" + Id + ">")]
    [InlineData(" < geoguessr.com/user/" + Id + " > ")]
    [InlineData("HTTPS://WWW.GeoGuessr.com/User/62C353A29D0D57E7B9A3383F")]
    [InlineData(Id)]
    [InlineData(" " + Id + " ")]
    [InlineData("62C353A29D0D57E7B9A3383F")]
    public void TryParseUserId_ReadsTheUserId(string input)
    {
        GeoGuessrProfileLink.TryParseUserId(input, out var userId).Should().BeTrue();
        userId.Should().Be(Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<>")]
    [InlineData("<")]
    [InlineData("Fibs")]
    [InlineData("62c353a29d0d57e7b9a3383")]
    [InlineData("62c353a29d0d57e7b9a3383ff")]
    [InlineData("62c353a29d0d57e7b9a3383g")]
    [InlineData("https://example.com/user/" + Id)]
    [InlineData("https://geoguessr.com.example.com/user/" + Id)]
    [InlineData("https://notgeoguessr.com/user/" + Id)]
    [InlineData("https://www.geoguessr.com@example.com/user/" + Id)]
    [InlineData("https://example.com/?u=https://www.geoguessr.com/user/" + Id)]
    [InlineData("ftp://www.geoguessr.com/user/" + Id)]
    [InlineData("https://www.geoguessr.com/maps/" + Id)]
    [InlineData("https://www.geoguessr.com/challenge/" + Id)]
    [InlineData("https://www.geoguessr.com/me/profile")]
    [InlineData("https://www.geoguessr.com/" + Id)]
    [InlineData("https://www.geoguessr.com/user/" + Id + "/maps")]
    [InlineData("https://www.geoguessr.com/user/" + Id + "ff")]
    [InlineData("user/" + Id)]
    public void TryParseUserId_RefusesAnythingElse(string? input)
    {
        GeoGuessrProfileLink.TryParseUserId(input, out var userId).Should().BeFalse();
        userId.Should().BeNull();
    }

    [Fact]
    public void For_IsALinkItReadsItself()
    {
        GeoGuessrProfileLink.For(Id).Should().Be("https://www.geoguessr.com/user/" + Id);
        GeoGuessrProfileLink.TryParseUserId(GeoGuessrProfileLink.For(Id), out var userId).Should().BeTrue();
        userId.Should().Be(Id);
    }
}
