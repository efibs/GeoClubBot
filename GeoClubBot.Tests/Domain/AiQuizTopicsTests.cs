using Entities;
using FluentAssertions;
using Xunit;

namespace GeoClubBot.Tests.Domain;

/// <summary>The quiz's topics (#581), as the rating model writes them.</summary>
public sealed class AiQuizTopicsTests
{
    [Theory]
    [InlineData("bollards", AiQuizTopic.Bollards)]
    [InlineData("Utility poles", AiQuizTopic.UtilityPoles)]
    [InlineData("poles and wires", AiQuizTopic.UtilityPoles)]
    [InlineData("license plates", AiQuizTopic.LicencePlates)]
    [InlineData("**Licence plates**", AiQuizTopic.LicencePlates)]
    [InlineData("road markings", AiQuizTopic.RoadLines)]
    [InlineData("trees", AiQuizTopic.Vegetation)]
    [InlineData("buildings", AiQuizTopic.Architecture)]
    [InlineData("cars & vehicles", AiQuizTopic.Vehicles)]
    [InlineData("car", AiQuizTopic.Vehicles)]
    [InlineData("Google car & camera", AiQuizTopic.GoogleCar)]
    [InlineData("camera generation", AiQuizTopic.GoogleCar)]
    [InlineData("writing & language", AiQuizTopic.WritingAndLanguage)]
    [InlineData("WritingAndLanguage", AiQuizTopic.WritingAndLanguage)]
    [InlineData("landscape", AiQuizTopic.Landscape)]
    [InlineData("other", AiQuizTopic.Other)]
    public void Parse_ReadsTheListsNames_AndCommonWordsForThem(string written, AiQuizTopic expected) =>
        AiQuizTopics.Parse(written).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sky")]
    public void Parse_ReadsNothingElse(string? written) => AiQuizTopics.Parse(written).Should().BeNull();

    [Fact]
    public void EveryTopic_ReadsBackFromItsName() =>
        AiQuizTopics.All.Select(topic => AiQuizTopics.Parse(AiQuizTopics.NameOf(topic))).Should().Equal(AiQuizTopics.All.Cast<AiQuizTopic?>());
}
