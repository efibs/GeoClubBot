using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Tools;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>
/// What a vision model's rating of a quiz picture is read as (#491). The checks are the point: the quiz
/// once showed flags, labelled maps and pictures that said nothing, and a model asked to judge them is
/// not trusted further than its reply holds together. Since #538 the writing it copies off the picture
/// is checked by the bot, and only what the guide's words teach is asked.
/// </summary>
public sealed class QuizRatingPromptTests
{
    private const string FullReply = """
        Map: no
        Text: none
        Country shown: no
        Region shown: no
        Lesson: country
        Country: medium
        Country wrong: Latvia; Lithuania; Finland
        Region: hard
        Region answer: Saaremaa
        Region wrong: Tartu County; Ida-Viru County; Harju County
        Clue: easy
        Clue answer: the red reflector on the bollard
        Clue wrong: yellow centre line; the snow pole; the concrete kerb
        """;

    private static readonly RatedQuizQuestion Country =
        new(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Medium);

    private static readonly RatedQuizQuestion Region =
        new(AiQuizQuestionKind.Region, "Saaremaa", ["Tartu County", "Ida-Viru County", "Harju County"], AiQuizDifficulty.Hard);

    private static readonly RatedQuizQuestion Clue =
        new(AiQuizQuestionKind.Clue, "The red reflector on the bollard", ["Yellow centre line", "The snow pole", "The concrete kerb"], AiQuizDifficulty.Easy);

    /// <summary>Towns and regions as the directory knows them: Estonia's, a Czech town whose name is a word, and Berlin.</summary>
    private static readonly PlaceIndex Places = PlaceIndex.Build(
    [
        Town("Tallinn", "EE", 430_000),
        Town("Kuressaare", "EE", 13_000),
        Region_("Saare", "EE"),
        Town("Most", "CZ", 65_000),
        Town("Berlin", "DE", 3_500_000)
    ]);

    [Fact]
    public void Parse_ReadsEveryQuestionTheLessonAllows_WithTheCountryAsTheTableNamesIt()
    {
        var rating = Parse(FullReply);

        rating.Understood.Should().BeTrue();
        rating.Questions.Should().BeEquivalentTo(new[] { Country, Clue }, options => options.WithStrictOrdering());
        rating.Lesson.Should().Be(QuizLesson.Country);
        rating.Withheld.Should().Equal("the guide's clue is country-wide");
        rating.IsMap.Should().BeFalse();
        rating.PictureText.Should().BeNull();
    }

    [Fact]
    public void Parse_AsksWhereInTheCountry_NotWhichCountry_WhenTheLessonIsARegion()
    {
        var rating = Parse(FullReply.Replace("Lesson: country", "Lesson: region (Saaremaa)"));

        rating.Questions.Should().BeEquivalentTo(new[] { Region, Clue }, options => options.WithStrictOrdering());
        rating.Withheld.Should().Equal("the guide's clue is regional");
    }

    [Fact]
    public void Parse_PrefersTheRegion_WhenTheModelSaysNoLesson()
    {
        var rating = Parse(FullReply.Replace("Lesson: country\n", string.Empty));

        rating.Lesson.Should().BeNull();
        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Region, AiQuizQuestionKind.Clue);
    }

    [Fact]
    public void Parse_AsksNothing_WhenTheGuidesWordsTellNoPlace()
    {
        var rating = Parse(FullReply.Replace("Lesson: country", "Lesson: neither"));

        rating.Understood.Should().BeTrue();
        rating.Questions.Should().BeEmpty();
        rating.Withheld.Should().Contain("the guide's words tell no place");
    }

    [Fact]
    public void Parse_AsksNothingOfAMap()
    {
        var rating = Parse(FullReply.Replace("Map: no", "Map: yes, an outline of the country"));

        rating.IsMap.Should().BeTrue();
        rating.Questions.Should().BeEmpty();
        rating.Withheld.Should().Equal("a map");
    }

    [Theory]
    [InlineData("country")]
    [InlineData("region")]
    public void Parse_AsksOnlyTheClue_OfAPhotoWithAMapSetIntoIt(string lesson)
    {
        // As PlonkIt's Rwanda picture was asked: a photo, no writing, the region coloured in on a small map (#625).
        var rating = Parse(FullReply.Replace("Map: no", "Map: no\nInset map: yes, bottom right, an area shaded")
            .Replace("Lesson: country", $"Lesson: {lesson}"));

        rating.IsMap.Should().BeFalse();
        rating.HasInsetMap.Should().BeTrue();
        rating.Questions.Should().BeEquivalentTo(new[] { Clue });
        rating.Withheld.Should().Equal("an inset map shows the place");
    }

    [Fact]
    public void Parse_AsksOnlyTheClue_WhenTheBotFoundTheMap_WhateverTheModelSaid()
    {
        var rating = QuizRatingPrompt.Parse(
            FullReply.Replace("Map: no", "Map: no\nInset map: no").Replace("Lesson: country", "Lesson: region"), "EE", Places, insetMapFound: true);

        rating.Questions.Should().BeEquivalentTo(new[] { Clue });
        rating.Withheld.Should().Equal("an inset map shows the place");
    }

    [Fact]
    public void BuildMessages_AsksForTheClueAlone_WhenTheBotFoundTheMap()
    {
        var form = QuizRatingPrompt.BuildMessages(QuizRounds.Picture("Volcanoes in the northwest."), "Rwanda", "data:image/png;base64,AAAA", insetMapFound: true)[1]
            .ToPlainText();

        form.Should().Contain("Clue answer:").And.Contain("Lesson:").And.Contain("Topic:");
        form.Should().NotContain("Region answer:").And.NotContain("Country wrong:").And.NotContain("Inset map:");
    }

    [Fact]
    public void Parse_KeepsTheRegion_WhenNoMapIsSetIntoThePhoto()
    {
        var rating = Parse(FullReply.Replace("Map: no", "Map: no\nInset map: no").Replace("Lesson: country", "Lesson: region"));

        rating.HasInsetMap.Should().BeFalse();
        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Region, AiQuizQuestionKind.Clue);
    }

    [Fact]
    public void BuildMessages_AsksForAMapSetIntoThePhoto_OnALineTheReplyIsReadBy()
    {
        var messages = QuizRatingPrompt.BuildMessages(QuizRounds.Picture("Volcanoes in the northwest."), "Rwanda", "data:image/png;base64,AAAA");

        messages[1].ToPlainText().Should().Contain("Inset map: yes or no");
        messages[0].ToPlainText().Should().Contain("Look at all four corners");
    }

    [Fact]
    public void Parse_AsksNothing_WhenTheWritingNamesATownOfTheCountry_WhateverTheModelSaid()
    {
        // As the map of Oslo was rated: no map, nothing shown, yet the town is written across it (#538).
        var rating = Parse(FullReply.Replace("Text: none", "Text: Nittedal; Tallinn; Bærum"));

        rating.Questions.Should().BeEmpty();
        rating.PictureText.Should().Be("Nittedal; Tallinn; Bærum");
        rating.Withheld.Should().Equal("its writing names Tallinn");
    }

    [Fact]
    public void Parse_AsksNothing_WhenTheWritingNamesACountry()
    {
        var rating = Parse(FullReply.Replace("Text: none", "Text: These are basically not seen in Latvia"));

        rating.Questions.Should().BeEmpty();
        rating.Withheld.Should().Equal("its writing names latvia");
    }

    [Theory]
    [InlineData("Text: www.transpordiamet.ee", "its writing names www.transpordiamet.ee")]
    [InlineData("Text: Berlin 840", "its writing names Berlin")]
    [InlineData("Text: Saare maakond", "its writing names Saare")]
    public void Parse_AsksNothing_WhenTheWritingGivesThePlaceAway(string text, string reason) =>
        Parse(FullReply.Replace("Text: none", text)).Withheld.Should().Equal(reason);

    [Fact]
    public void Parse_KeepsTheQuestions_WhenTheWritingNamesOnlyASmallTownAbroad()
    {
        var rating = Parse(FullReply.Replace("Text: none", "Text: Most poles look like this; © Google"));

        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Country, AiQuizQuestionKind.Clue);
    }

    [Fact]
    public void Parse_ReadsWritingCopiedOverSeveralLines()
    {
        const string reply = """
            Map: no
            Text:
            Oslo
            Tallinn
            Image capture: Jun 2019
            Country shown: no
            Lesson: country
            Country: easy
            Country wrong: Latvia; Lithuania; Finland
            """;

        var rating = Parse(reply);

        rating.PictureText.Should().Be("Oslo; Tallinn; Image capture: Jun 2019");
        rating.Questions.Should().BeEmpty();
    }

    [Fact]
    public void Parse_LeavesOutTheClue_WhenTheWritingSpellsItOut()
    {
        var rating = Parse(FullReply.Replace("Text: none", "Text: red reflector"));

        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Country);
        rating.Withheld.Should().Contain("its writing spells out the clue");
    }

    [Fact]
    public void Parse_LeavesOutTheRegion_WhenTheWritingSpellsItOut()
    {
        var rating = Parse(FullReply.Replace("Lesson: country", "Lesson: region").Replace("Region answer: Saaremaa", "Region answer: Hiiumaa island")
            .Replace("Text: none", "Text: Hiiumaa"));

        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Clue);
        rating.Withheld.Should().Contain("its writing spells out the region");
    }

    [Fact]
    public void Parse_IsUnchecked_WhenThePicturesWritingCannotBeCheckedAgainstTheTowns()
    {
        var rating = QuizRatingPrompt.Parse(FullReply.Replace("Text: none", "Text: Nittedal"), "EE", PlaceIndex.Empty);

        rating.PlacesUnchecked.Should().BeTrue("a town the lists would know may be written there");
        QuizRatingPrompt.Parse(FullReply, "EE", PlaceIndex.Empty).PlacesUnchecked.Should().BeFalse("a picture without writing needs no list");
        QuizRatingPrompt.Parse(FullReply.Replace("Text: none", "Text: Latvia"), "EE", PlaceIndex.Empty).PlacesUnchecked
            .Should().BeFalse("a country needs no list, and nothing is left to ask");
    }

    [Theory]
    [InlineData("Text: none.")]
    [InlineData("Text: No text")]
    [InlineData("Text: n/a")]
    [InlineData("Text: -")]
    public void Parse_ReadsNoWriting(string text) =>
        Parse(FullReply.Replace("Text: none", text)).PictureText.Should().BeNull();

    [Fact]
    public void Parse_DropsTheCountryQuestion_WhenThePictureShowsTheCountry()
    {
        var rating = Parse(FullReply.Replace("Country shown: no", "Country shown: yes, the flag"));

        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Clue);
    }

    [Fact]
    public void Parse_DropsTheRegionQuestion_WhenThePictureNamesTheRegion()
    {
        var rating = Parse(FullReply.Replace("Lesson: country", "Lesson: region").Replace("Region shown: no", "Region shown: yes (Khovd, Altai)"));

        rating.Questions.Select(question => question.Kind).Should().Equal(AiQuizQuestionKind.Clue);
    }

    [Fact]
    public void Parse_KeepsTheModelsNo()
    {
        const string reply = """
            Country shown: no
            Region shown: no
            Country: no
            Country wrong: Latvia; Lithuania; Finland
            Region: no
            Clue: no
            """;

        var rating = Parse(reply);

        rating.Understood.Should().BeTrue("a picture that makes no question is a rating, and is not asked about again");
        rating.Questions.Should().BeEmpty();
    }

    [Fact]
    public void Parse_LeavesOutACountryQuestion_WhoseWrongAnswersAreNotThreeOtherCountries()
    {
        var reply = FullReply.Replace("Latvia; Lithuania; Finland", "Latvia; Estonia; Narnia");

        Parse(reply).Questions.Should().NotContain(question => question.Kind == AiQuizQuestionKind.Country);
    }

    [Fact]
    public void Parse_LeavesOutAQuestion_WhoseRightAnswerIsAmongTheWrongOnes()
    {
        var reply = FullReply.Replace("Lesson: country", "Lesson: region").Replace("Tartu County; Ida-Viru County", "Saaremaa; Ida-Viru County");

        Parse(reply).Questions.Should().NotContain(question => question.Kind == AiQuizQuestionKind.Region);
    }

    [Fact]
    public void Parse_LeavesOutAnAnswerTooLongForAButton()
    {
        var reply = FullReply.Replace("the red reflector on the bollard", new string('x', QuizRatingPrompt.MaxOptionLength + 1));

        Parse(reply).Questions.Should().NotContain(question => question.Kind == AiQuizQuestionKind.Clue);
    }

    [Fact]
    public void Parse_ReadsMarkdownAndCommas()
    {
        const string reply = """
            - **Country shown:** no
            - **Lesson:** Country
            - **Country:** Hard
            - **Country wrong:** Latvia, Lithuania, Finland
            """;

        Parse(reply).Questions.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new RatedQuizQuestion(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Hard));
    }

    [Theory]
    [InlineData("")]
    [InlineData("I'm sorry, I cannot see the image.")]
    [InlineData("The picture shows a road in Estonia with bollards.")]
    public void Parse_ReadsNoRating_IntoAReplyOfAnotherForm(string reply) =>
        Parse(reply).Understood.Should().BeFalse();

    [Fact]
    public void BuildMessages_GivesTheModelTheGuidesWords_AndThePicture_AndAsksForTheMapTheWritingAndTheLesson()
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band.");

        var messages = QuizRatingPrompt.BuildMessages(picture, "Estonia", "data:image/png;base64,AAAA");

        messages.Should().HaveCount(2);
        messages[1].ToPlainText().Should().Contain("Country: Estonia").And.Contain("Section: Estonia > Bollards")
            .And.Contain("The guide says: Estonian bollards carry a red reflector on a black band.")
            .And.Contain("Map: yes or no").And.Contain("Text: every word written on the picture").And.Contain("Lesson: country, region or neither");
        messages[1].Parts.OfType<AiImagePart>().Select(part => part.Url).Should().Equal("data:image/png;base64,AAAA");
    }

    [Fact]
    public void Parse_KeepsEachQuestionsHowToTell_AsAShortSentence()
    {
        var rating = Parse(FullReply.Replace("Lesson: country", "Lesson: region")
            + "\nRegion tell: \"the red reflector band only appears on Saaremaa's ring road\""
            + "\nClue tell: Estonia is the only Baltic country with a red reflector!"
            + "\nCountry tell: a red reflector on a black band means Estonia.");

        rating.Questions.Single(question => question.Kind == AiQuizQuestionKind.Region).HowToTell
            .Should().Be("The red reflector band only appears on Saaremaa's ring road.");
        rating.Questions.Single(question => question.Kind == AiQuizQuestionKind.Clue).HowToTell
            .Should().Be("Estonia is the only Baltic country with a red reflector!");
    }

    [Theory]
    [InlineData("no")]
    [InlineData("none.")]
    [InlineData("")]
    public void Parse_LeavesOutAHowToTellTheModelCouldNotWrite(string tell) =>
        Parse(FullReply + "\nCountry tell: " + tell).Questions[0].HowToTell.Should().BeNull();

    [Fact]
    public void Parse_LeavesOutAHowToTellThatIsNoShortLine() =>
        Parse(FullReply + "\nCountry tell: " + new string('a', QuizRatingPrompt.MaxTellLength + 1)).Questions[0].HowToTell.Should().BeNull();

    [Fact]
    public void BuildMessages_AsksForAHowToTellPerQuestion()
    {
        var messages = QuizRatingPrompt.BuildMessages(QuizRounds.Picture("Estonian bollards."), "Estonia", "data:image/png;base64,AAAA");

        messages[1].ToPlainText().Should().Contain("Country tell:").And.Contain("Region tell:").And.Contain("Clue tell:");
        messages[0].ToPlainText().Should().Contain("Use only what the guide's words say");
    }

    [Fact]
    public void Parse_KeepsAWhyNotPerWrongAnswer_InTheWrongAnswersOrder()
    {
        var rating = Parse(FullReply + "\nCountry why not: Finland: Finnish bollards have a yellow band; Republic of Latvia: white reflectors; Lithuania: no");

        rating.Questions[0].DecoyNotes.Should().Equal("White reflectors.", string.Empty, "Finnish bollards have a yellow band.");
    }

    [Fact]
    public void Parse_KeepsWhyNotLinesWrittenOneAWrongAnswerPerLine()
    {
        var rating = Parse(FullReply.Replace("Lesson: country", "Lesson: region")
            + "\nRegion why not:\n- Tartu County: inland, no sea ice roads\n- Harju County: Tallinn's suburbs\nClue tell: no");

        rating.Questions.Single(question => question.Kind == AiQuizQuestionKind.Region).DecoyNotes
            .Should().Equal("Inland, no sea ice roads.", string.Empty, "Tallinn's suburbs.");
    }

    [Theory]
    [InlineData("no")]
    [InlineData("Sweden: it is not in the answers")]
    [InlineData("Latvia white reflectors")]
    public void Parse_KeepsNoWhyNot_ThatNamesNoWrongAnswer(string line) =>
        Parse(FullReply + "\nCountry why not: " + line).Questions[0].DecoyNotes.Should().BeEmpty();

    [Fact]
    public void BuildMessages_AsksWhyEachWrongAnswerIsWrong_AndToLeaveOutWhatCannotBeBacked()
    {
        var messages = QuizRatingPrompt.BuildMessages(QuizRounds.Picture("Estonian bollards."), "Estonia", "data:image/png;base64,AAAA");

        messages[1].ToPlainText().Should().Contain("Country why not:").And.Contain("Region why not:").And.Contain("Clue why not:");
        messages[0].ToPlainText().Should().Contain("leave out any wrong answer you cannot back");
    }

    [Fact]
    public void Parse_ReadsTheTopic_AndCallsAnythingOffTheListOther()
    {
        Parse(FullReply.Replace("Lesson: country", "Topic: bollards\nLesson: country")).Topic.Should().Be(AiQuizTopic.Bollards);
        Parse(FullReply.Replace("Lesson: country", "Topic: the sky\nLesson: country")).Topic.Should().Be(AiQuizTopic.Other);
        Parse(FullReply).Topic.Should().Be(AiQuizTopic.Other);
    }

    [Fact]
    public void BuildMessages_AsksForTheTopicFromTheList()
    {
        var messages = QuizRatingPrompt.BuildMessages(QuizRounds.Picture("Estonian bollards."), "Estonia", "data:image/png;base64,AAAA");

        messages[1].ToPlainText().Should().Contain("Topic: one from the list");
        messages[0].ToPlainText().Should().Contain("utility poles, road signs, licence plates");
    }

    private static QuizRating Parse(string reply) => QuizRatingPrompt.Parse(reply, "EE", Places);

    private static KnownPlace Town(string name, string countryCode, long population) =>
        new(KnownPlaceKind.Town, name, [], countryCode, null, null, [], 0, 0, population, null);

    private static KnownPlace Region_(string name, string countryCode) =>
        new(KnownPlaceKind.Region, name, [], countryCode, null, null, [], 0, 0, 0, new PlaceBounds(0, 0, 1, 1));
}
