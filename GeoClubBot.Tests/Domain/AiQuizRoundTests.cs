using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Xunit;

namespace GeoClubBot.Tests.Domain;

/// <summary>A quiz round's rules (#491): one guess each, scored by difficulty, none once the answer is out.</summary>
public sealed class AiQuizRoundTests
{
    [Theory]
    [InlineData(AiQuizDifficulty.Easy, 10)]
    [InlineData(AiQuizDifficulty.Medium, 20)]
    [InlineData(AiQuizDifficulty.Hard, 30)]
    public void ARightGuess_ScoresTheDifficulty(AiQuizDifficulty difficulty, int points)
    {
        var round = QuizRounds.Round(difficulty: difficulty);

        var guess = round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt);

        guess!.Correct.Should().BeTrue();
        guess.Points.Should().Be(points);
    }

    [Theory]
    [InlineData(AiQuizDifficulty.Easy, -3)]
    [InlineData(AiQuizDifficulty.Medium, -7)]
    [InlineData(AiQuizDifficulty.Hard, -10)]
    public void AWrongGuess_LosesAThirdOfTheValue(AiQuizDifficulty difficulty, int points)
    {
        var round = QuizRounds.Round(difficulty: difficulty);

        var guess = round.Guess(7, 0, QuizRounds.AskedAt);

        guess!.Correct.Should().BeFalse();
        guess.Points.Should().Be(points);
    }

    [Theory]
    [InlineData(AiQuizDifficulty.Easy)]
    [InlineData(AiQuizDifficulty.Medium)]
    [InlineData(AiQuizDifficulty.Hard)]
    public void BlindGuessing_EarnsAboutNothing(AiQuizDifficulty difficulty)
    {
        // One right in four: the expected score of a blind guess, times four.
        var fourGuesses = AiQuizScoring.PointsFor(difficulty, correct: true) + 3 * AiQuizScoring.PointsFor(difficulty, correct: false);

        Math.Abs(fourGuesses).Should().BeLessThanOrEqualTo(1, "a third of the value is the break-even cost among four answers");
    }

    [Fact]
    public void EachMemberGuessesOnce()
    {
        var round = QuizRounds.Round();
        round.Guess(7, 0, QuizRounds.AskedAt);

        round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt).Should().BeNull();
        round.Guesses.Should().ContainSingle();
    }

    [Fact]
    public void NobodyGuesses_OnceTheAnswerIsOut()
    {
        var round = QuizRounds.Round();
        round.Reveal(QuizRounds.AskedAt).Should().BeTrue();

        round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt).Should().BeNull();
        round.Reveal(QuizRounds.AskedAt).Should().BeFalse("it is revealed once");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void AnOptionThatIsNoneOfTheFour_IsNoGuess(int option) =>
        QuizRounds.Round().Guess(7, option, QuizRounds.AskedAt).Should().BeNull();

    [Fact]
    public void TheAnswerIsDue_AfterTheRevealDelay() =>
        QuizRounds.Round().RevealAtUtc.Should().Be(QuizRounds.AskedAt.AddMinutes(10));

    private static readonly AiQuizSpeedRule Speed = new(TimeSpan.FromSeconds(30), 50);

    [Theory]
    [InlineData(0, 20)]
    [InlineData(30, 20)]
    [InlineData(315, 15)]
    [InlineData(600, 10)]
    public void ARightGuess_LosesPointsEvenly_AfterTheFullPointsTime_DownToHalfAtTheReveal(int seconds, int points)
    {
        var round = QuizRounds.Round(difficulty: AiQuizDifficulty.Medium, speed: Speed);

        var guess = round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt.AddSeconds(seconds));

        guess!.Points.Should().Be(points);
    }

    [Fact]
    public void AWrongGuess_CostsTheSame_HoweverLate()
    {
        var round = QuizRounds.Round(difficulty: AiQuizDifficulty.Medium, speed: Speed);

        round.Guess(7, 0, QuizRounds.AskedAt.AddMinutes(9))!.Points.Should().Be(-7);
    }

    [Fact]
    public void ARoundWithoutSpeedPoints_ScoresInFull_WheneverTheAnswerCame()
    {
        var round = QuizRounds.Round(difficulty: AiQuizDifficulty.Hard);

        round.Speed.Should().BeNull();
        round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt.AddMinutes(9))!.Points.Should().Be(30);
    }

    [Fact]
    public void TheSpeedRule_NeverFalls_WhenTheQuestionIsOpenNoLongerThanTheFullPointsTime() =>
        new AiQuizSpeedRule(TimeSpan.FromSeconds(60), 50).PointsFor(20, TimeSpan.FromSeconds(59), TimeSpan.FromSeconds(30)).Should().Be(20);

    private static readonly AiQuizStreakBonus Streaks = new([5, 10, 20], 50);

    [Fact]
    public void ARightGuess_ExtendsTheRun_AndAWrongOneEndsIt()
    {
        var right = QuizRounds.Round();
        var wrong = QuizRounds.Round();

        right.Guess(7, right.CorrectIndex, QuizRounds.AskedAt, streakBefore: 2, Streaks)!.Streak.Should().Be(3);
        wrong.Guess(7, 0, QuizRounds.AskedAt, streakBefore: 2, Streaks)!.Streak.Should().Be(0);
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 10)]
    [InlineData(9, 10)]
    [InlineData(19, 10)]
    [InlineData(20, 0)]
    public void TheAnswerReachingAMilestone_ScoresHalfAgain(int streakBefore, int bonus)
    {
        var round = QuizRounds.Round(difficulty: AiQuizDifficulty.Medium);

        var guess = round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt, streakBefore, Streaks)!;

        guess.BonusPoints.Should().Be(bonus);
        guess.Points.Should().Be(20 + bonus);
    }

    [Fact]
    public void TheBonus_IsHalfOfWhatASlowAnswerScored()
    {
        var round = QuizRounds.Round(difficulty: AiQuizDifficulty.Medium, speed: Speed);

        var guess = round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt.AddMinutes(10), streakBefore: 4, Streaks)!;

        guess.Points.Should().Be(15, "10 at the reveal, and half of that again");
        guess.BonusPoints.Should().Be(5);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(5, 10)]
    [InlineData(12, 20)]
    [InlineData(20, null)]
    public void TheNextMilestone_FollowsTheRun(int streak, int? next) =>
        Streaks.NextAfter(streak).Should().Be(next);
}
