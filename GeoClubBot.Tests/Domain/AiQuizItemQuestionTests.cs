using Entities;
using FluentAssertions;
using Xunit;

namespace GeoClubBot.Tests.Domain;

/// <summary>
/// A quiz question's difficulty learned from the members' guesses (#538): the model's rating stands until
/// enough members have guessed, then the share who got it right decides, at the configured thresholds.
/// </summary>
public sealed class AiQuizItemQuestionTests
{
    private static readonly AiQuizDifficultyLearning Learning = new(MinGuesses: 5, EasyAtPercent: 70, MediumAtPercent: 40);

    [Theory]
    [InlineData(10, 7, AiQuizDifficulty.Easy)]
    [InlineData(10, 6, AiQuizDifficulty.Medium)]
    [InlineData(10, 4, AiQuizDifficulty.Medium)]
    [InlineData(10, 3, AiQuizDifficulty.Hard)]
    [InlineData(5, 0, AiQuizDifficulty.Hard)]
    [InlineData(5, 5, AiQuizDifficulty.Easy)]
    public void Judge_FollowsTheShareRight_AtTheThresholds(int guesses, int right, AiQuizDifficulty expected) =>
        Learning.Judge(AiQuizDifficulty.Medium, guesses, right).Should().Be(expected);

    [Fact]
    public void Judge_KeepsTheModelsRating_UntilEnoughGuesses() =>
        Learning.Judge(AiQuizDifficulty.Hard, 4, 4).Should().Be(AiQuizDifficulty.Hard);

    [Fact]
    public void Judge_NeverLearns_WithNoMinimum() =>
        (Learning with { MinGuesses = 0 }).Judge(AiQuizDifficulty.Hard, 100, 100).Should().Be(AiQuizDifficulty.Hard);

    [Fact]
    public void Learn_KeepsTheModelsRatingBeside_TheLearnedOne()
    {
        var question = AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Monaco", ["France", "Italy", "Spain"], AiQuizDifficulty.Hard);

        question.Learn(6, 5, Learning);

        question.Difficulty.Should().Be(AiQuizDifficulty.Easy, "five of six right is no hard question, whatever the model thought");
        question.RatedDifficulty.Should().Be(AiQuizDifficulty.Hard);
        (question.Guesses, question.RightGuesses).Should().Be((6, 5));
    }

    [Fact]
    public void Create_KeepsWhatMembersMadeOfIt_ForEachPicture()
    {
        var question = AiQuizItemQuestion.Create(AiQuizQuestionKind.Region, "Northern Honshu", ["Kyushu", "Shikoku", "Hokkaido"], AiQuizDifficulty.Medium);
        question.Learn(5, 1, Learning);

        var item = AiQuizItem.Create(Guid.NewGuid(), 2, "hash", "japan", "guide", "model", DateTimeOffset.UnixEpoch, [question]);

        var stored = item.Questions.Should().ContainSingle().Which;
        stored.ChunkId.Should().Be(item.ChunkId);
        (stored.Difficulty, stored.RatedDifficulty, stored.Guesses, stored.RightGuesses)
            .Should().Be((AiQuizDifficulty.Hard, AiQuizDifficulty.Medium, 5, 1));
    }

    [Fact]
    public void Learn_RefusesMoreRightThanGuessed()
    {
        var question = AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Monaco", ["France", "Italy", "Spain"], AiQuizDifficulty.Hard);

        var act = () => question.Learn(2, 3, Learning);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
