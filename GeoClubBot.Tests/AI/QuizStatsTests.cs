using Entities;
using FluentAssertions;
using NSubstitute;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>A member's quiz stats (#586): accuracy by country, region and topic, and what they miss most.</summary>
public sealed class QuizStatsTests
{
    private static QuizAnswerRecord Country(string country, bool right, string? chosen = null, AiQuizTopic? topic = AiQuizTopic.Bollards) =>
        new(AiQuizQuestionKind.Country, country, null, topic, right, chosen ?? country);

    [Fact]
    public void Stats_CountAccuracyByCountryRegionAndTopic()
    {
        QuizAnswerRecord[] answers =
        [
            Country("Estonia", true),
            Country("Estonia", false, "Latvia"),
            Country("Latvia", false, "Lithuania", AiQuizTopic.UtilityPoles),
            new(AiQuizQuestionKind.Region, "Brazil", "Bahia", AiQuizTopic.Vegetation, true, "Bahia"),
            new(AiQuizQuestionKind.Clue, "Brazil", null, null, false, "Some clue")
        ];

        var stats = QuizStats.Of(7, answers);

        stats.Answers.Should().Be(5);
        stats.Right.Should().Be(2);
        stats.Percent.Should().Be(40);
        stats.Countries.Should().Equal(new QuizAccuracy("Brazil", 2, 1), new QuizAccuracy("Estonia", 2, 1), new QuizAccuracy("Latvia", 1, 0));
        stats.Regions.Should().Equal(new QuizAccuracy("Bahia (Brazil)", 1, 1));
        stats.Topics.Should().Equal(
            new QuizAccuracy("Bollards", 2, 1),
            new QuizAccuracy("Utility poles", 1, 0),
            new QuizAccuracy("Vegetation", 1, 1));
    }

    [Fact]
    public void Stats_RankTheMostMissedCountries_AndWhatTheyWereTakenFor()
    {
        QuizAnswerRecord[] answers =
        [
            Country("Latvia", false, "Lithuania"),
            Country("Latvia", false, "Lithuania"),
            Country("Latvia", false, "Estonia"),
            Country("Estonia", false, "Latvia"),
            Country("Estonia", true),
            Country("Finland", true)
        ];

        var stats = QuizStats.Of(7, answers);

        stats.MostMissed.Select(country => country.Name).Should().Equal("Latvia", "Estonia");
        stats.Confusions.Should().Equal(
            new QuizConfusion("Latvia", "Lithuania", 2),
            new QuizConfusion("Estonia", "Latvia", 1),
            new QuizConfusion("Latvia", "Estonia", 1));
    }

    [Fact]
    public void Stats_ShowAtMostAFewLinesEach()
    {
        var answers = Enumerable.Range(0, 30).Select(n => Country($"Country {n:D2}", false, "Elsewhere")).ToList();

        var stats = QuizStats.Of(7, answers);

        stats.Countries.Should().HaveCount(QuizStats.ListLength);
        stats.MostMissed.Should().HaveCount(QuizStats.ListLength);
        stats.Confusions.Should().HaveCount(QuizStats.ConfusionCount);
    }

    [Fact]
    public async Task OnlyAnAdmin_ReadsAnotherMembersStats()
    {
        var rounds = Substitute.For<IAiQuizRoundRepository>();
        rounds.ReadAnswersAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<QuizAnswerRecord>>([Country("Estonia", true)]));
        var handler = new ReadQuizStatsHandler(rounds);

        (await handler.Handle(new ReadQuizStatsQuery(8, 7, IsAdmin: false), CancellationToken.None)).Error.Code.Should().Be(QuizErrorCodes.NotYourStats);
        (await handler.Handle(new ReadQuizStatsQuery(8, 7, IsAdmin: true), CancellationToken.None)).Value.UserId.Should().Be(8);
        (await handler.Handle(new ReadQuizStatsQuery(7, 7, IsAdmin: false), CancellationToken.None)).Value.Answers.Should().Be(1);
    }
}
