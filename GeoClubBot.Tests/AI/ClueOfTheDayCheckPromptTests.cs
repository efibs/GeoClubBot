using FluentAssertions;
using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.ClueOfTheDay;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>
/// The clue of the day's vision check (#555): what the model is shown, and what is made of its reply —
/// only a picture that shows the clue and words that tell it, with an explanation written, are posted.
/// </summary>
public sealed class ClueOfTheDayCheckPromptTests
{
    [Fact]
    public void BuildMessages_ShowsTheCountry_TheHeadingsWithoutTheGuideTitle_TheWords_AndThePicture()
    {
        var hit = Hit("This village has a very unique appearance because of both the rainbow to the south and a big sun to the north:",
            "Comprehensive Argentina Guide > 5.3. Chubut > 5.3.3. Distinctive Places > Dr. Atilio Oscar Viglione");

        var messages = ClueOfTheDayCheckPrompt.BuildMessages(hit, "Argentina", "data:image/png;base64,AAAA");

        messages.Should().HaveCount(2);
        messages[0].ToPlainText().Should().Be(ClueOfTheDayCheckPrompt.SystemPrompt);
        messages[1].ToPlainText().Should().Contain("Country: Argentina")
            .And.Contain("Guide: Comprehensive Argentina Guide")
            .And.Contain("Headings: 5.3. Chubut > 5.3.3. Distinctive Places > Dr. Atilio Oscar Viglione")
            .And.Contain("The guide says: This village has a very unique appearance")
            .And.Contain("Explanation: the sentences for the post, or \"none\"");
        messages[1].Parts.OfType<AiImagePart>().Select(part => part.Url).Should().Equal("data:image/png;base64,AAAA");
    }

    [Fact]
    public void Parse_Approves_AndKeepsTheExplanation_WithoutCitationsOrMarkup()
    {
        var verdict = ClueOfTheDayCheckPrompt.Parse("""
            **Picture:** yes
            **Words:** yes
            **Reason:** none
            **Explanation:** In Vorarlberg the yellow stickers on poles are twice the size of those in the rest of Austria. [1]
            """);

        verdict.Should().Be(new ClueCheckVerdict(true, true,
            "In Vorarlberg the yellow stickers on poles are twice the size of those in the rest of Austria.", null));
    }

    [Fact]
    public void Parse_JoinsAnExplanationBrokenOverLines()
    {
        var verdict = ClueOfTheDayCheckPrompt.Parse("""
            Picture: yes
            Words: yes
            Reason: none
            Explanation: In Mato Grosso do Sul, round poles
            with a long insulator are common.
            """);

        verdict.Explanation.Should().Be("In Mato Grosso do Sul, round poles with a long insulator are common.");
    }

    [Theory]
    [InlineData("Picture: no\nWords: yes\nReason: a bar-chart icon\nExplanation: none", "a bar-chart icon")]
    [InlineData("Picture: no\nWords: yes\nReason: none\nExplanation: none", "the picture shows no clue")]
    [InlineData("Picture: yes\nWords: no\nReason: refers to \"the normal one\", which is not shown\nExplanation: none", "refers to \"the normal one\", which is not shown")]
    [InlineData("Picture: yes\nWords: yes\nReason: none\nExplanation: none", "no explanation was written")]
    public void Parse_TurnsDown_WithTheReason(string reply, string reason)
    {
        var verdict = ClueOfTheDayCheckPrompt.Parse(reply);

        verdict.Understood.Should().BeTrue();
        verdict.Usable.Should().BeFalse();
        verdict.Explanation.Should().BeNull();
        verdict.Reason.Should().Be(reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("I'm sorry, I can't help with that.")]
    [InlineData("The picture shows a pole in a field.")]
    [InlineData("Picture: yes\nExplanation: A pole.")]
    public void Parse_DoesNotUnderstand_AReplyNotInTheForm(string reply)
    {
        ClueOfTheDayCheckPrompt.Parse(reply).Should().Be(ClueCheckVerdict.NotUnderstood);
    }

    [Fact]
    public void Parse_CutsALongExplanation_AtASentence()
    {
        var sentence = "Look for a white band at eye height on the poles. ";
        var verdict = ClueOfTheDayCheckPrompt.Parse($"Picture: yes\nWords: yes\nReason: none\nExplanation: {string.Concat(Enumerable.Repeat(sentence, 20))}");

        verdict.Explanation!.Length.Should().BeLessThanOrEqualTo(ClueOfTheDayCheckPrompt.MaxExplanationLength);
        verdict.Explanation.Should().EndWith("poles.");
    }

    [Fact]
    public void SystemPrompt_SaysWhatGoogleDrawsOverStreetView()
    {
        ClueOfTheDayCheckPrompt.SystemPrompt.Should().Contain("Explain only the clue the guide's words name")
            .And.Contain("road names and numbers in flat white");
    }

    [Theory]
    [InlineData("Look for a blue river and M41 painted on the road.", "The river is very blue.", true)]
    [InlineData("Seen along the BR-101.", "Common on the coast.", true)]
    [InlineData("Seen along the BR-101.", "Common along BR 101 on the coast.", false)]
    [InlineData("The M41 follows the river.", "The m41 runs beside it.", false)]
    [InlineData("A 3-armed pole with 2 insulators.", "Poles with three arms.", false)]
    [InlineData("Look for the blue river between mountains.", "The river is very blue.", false)]
    public void NamesARoadNumberOfItsOwn_OnlyWhenTheGuideDoesNotGiveIt(string explanation, string guideWords, bool expected)
    {
        ClueOfTheDayCheckPrompt.NamesARoadNumberOfItsOwn(explanation, Hit(guideWords, "Guide > Biomes")).Should().Be(expected);
    }

    [Fact]
    public void NamesARoadNumberOfItsOwn_CountsHeadings_ButNotAnotherModelsDescription()
    {
        const string explanation = "Seen along the M41.";

        ClueOfTheDayCheckPrompt.NamesARoadNumberOfItsOwn(explanation, Hit("A blue river.", "Guide > M41")).Should().BeFalse();
        ClueOfTheDayCheckPrompt.NamesARoadNumberOfItsOwn(explanation,
            Hit("A blue river.", "Guide > Biomes") with { GeneratedCaption = "A road marked M41." }).Should().BeTrue();
    }

    private static KnowledgeHit Hit(string text, string sectionPath) =>
        new(Guid.NewGuid(), 0f, KnowledgeChunkKind.Image, text, "https://docs.google.com/document/d/x#heading=h.1",
            "https://bot.example/api/v1/ai/images/abc.jpg", "Comprehensive Argentina Guide", "argentina", sectionPath, null, 0, "gdoc", "x", "p3-img");
}
