using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Retrieval;
using UseCases.UseCases.AI.Tools;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>Guessing, revealing, the leaderboard and the nightly rating run of the quiz (#491).</summary>
public sealed class QuizRoundHandlersTests
{
    private const string Model = "vendor/vision:free";

    private readonly IAiQuizRoundRepository _rounds = Substitute.For<IAiQuizRoundRepository>();
    private readonly IAiQuizItemRepository _items = Substitute.For<IAiQuizItemRepository>();
    private readonly IAiQuizPracticeRepository _practice = Substitute.For<IAiQuizPracticeRepository>();
    private readonly FakeTimeProvider _time = new(QuizRounds.AskedAt.AddMinutes(1));
    private readonly AiQuizConfiguration _settings = new();

    public QuizRoundHandlersTests()
    {
        _rounds.ReadScoresAsync(Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<QuizScoreLine>>([]));
        _rounds.ReadTalliesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>>(new Dictionary<AiQuizQuestionKind, QuizTally>()));
    }

    [Fact]
    public async Task Guess_JudgesTheQuestionsDifficultyByEveryGuess_ThisOneIncluded()
    {
        var round = Stored(QuizRounds.Round(difficulty: AiQuizDifficulty.Hard));
        var question = AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Hard);
        _items.ReadQuestionAsync(round.ChunkId, round.Kind, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizItemQuestion?>(question));
        _rounds.ReadTalliesAsync(round.ChunkId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>>(
                new Dictionary<AiQuizQuestionKind, QuizTally> { [AiQuizQuestionKind.Country] = new(4, 3), [AiQuizQuestionKind.Region] = new(9, 0) }));

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        question.Guesses.Should().Be(5);
        question.RightGuesses.Should().Be(4);
        question.Difficulty.Should().Be(AiQuizDifficulty.Easy, "4 of 5 members got the Monaco-like question right: 80 % is easy");
        question.RatedDifficulty.Should().Be(AiQuizDifficulty.Hard);
        result.Value.Guess.Points.Should().Be(30, "the round keeps the points it was posted with");
    }

    [Theory]
    [InlineData(true, 4, 5)]
    [InlineData(false, 4, 0)]
    public async Task Guess_AtTheDailyQuestion_CarriesTheDailyStreak(bool right, int before, int after)
    {
        var round = QuizRounds.Round();
        round.MakeDaily(new DateOnly(2026, 11, 21), QuizRounds.AskedAt.AddDays(1));
        Stored(round);
        _rounds.ReadDailyStreaksAsync(Arg.Is<IReadOnlyCollection<ulong>>(users => users.Contains(7UL)), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<ulong, int>>(new Dictionary<ulong, int> { [7] = before }));

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, right ? round.CorrectIndex : (round.CorrectIndex + 1) % 4), CancellationToken.None);

        result.Value.DailyStreakBefore.Should().Be(before);
        result.Value.DailyStreak.Should().Be(after);
    }

    [Fact]
    public async Task Guess_AMiss_JoinsTheMembersPractice()
    {
        var round = Stored(QuizRounds.Round());

        await Guess().Handle(new GuessQuizCommand(round.Id, 7, (round.CorrectIndex + 1) % 4), CancellationToken.None);

        _practice.Received(1).Add(Arg.Is<AiQuizPracticeCard>(card => card.UserId == 7 && card.ChunkId == round.ChunkId));
    }

    [Fact]
    public async Task Guess_AtAnyOtherQuestion_HasNoDailyStreak()
    {
        var round = Stored(QuizRounds.Round());

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        result.Value.DailyStreak.Should().BeNull();
        await _rounds.DidNotReceiveWithAnyArgs().ReadDailyStreaksAsync(default!);
    }

    [Fact]
    public async Task Guess_KeepsTheModelsDifficulty_UntilEnoughMembersGuessed()
    {
        var round = Stored(QuizRounds.Round(difficulty: AiQuizDifficulty.Hard));
        var question = AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Hard);
        _items.ReadQuestionAsync(round.ChunkId, round.Kind, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizItemQuestion?>(question));
        _rounds.ReadTalliesAsync(round.ChunkId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>>(
                new Dictionary<AiQuizQuestionKind, QuizTally> { [AiQuizQuestionKind.Country] = new(3, 3) }));

        await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        question.Guesses.Should().Be(4);
        question.Difficulty.Should().Be(AiQuizDifficulty.Hard);
    }

    [Fact]
    public async Task Guess_StillCounts_WhenThePicturesRatingNoLongerMakesTheQuestion()
    {
        var round = Stored(QuizRounds.Round());
        _items.ReadQuestionAsync(Arg.Any<Guid>(), Arg.Any<AiQuizQuestionKind>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizItemQuestion?>(null));

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _rounds.DidNotReceiveWithAnyArgs().ReadTalliesAsync(default, default);
    }

    [Fact]
    public async Task Guess_ContinuesTheMembersRun_AndPaysTheMilestoneBonus()
    {
        var round = Stored(QuizRounds.Round(difficulty: AiQuizDifficulty.Hard));
        _rounds.ReadStreaksAsync(Arg.Is<IReadOnlyCollection<ulong>>(ids => ids.Contains(7UL)), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<ulong, QuizStreak>>(new Dictionary<ulong, QuizStreak> { [7] = new(4, 4) }));

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        result.Value.Guess.Streak.Should().Be(5);
        result.Value.Guess.BonusPoints.Should().Be(15);
        result.Value.Guess.Points.Should().Be(45);
        result.Value.StreakBefore.Should().Be(4);
        result.Value.BestStreak.Should().Be(5);
        result.Value.NextMilestone.Should().Be(10);
    }

    [Fact]
    public async Task Guess_RecordsTheGuess_AndAddsItToTheMembersScores()
    {
        var round = Stored(QuizRounds.Round(difficulty: AiQuizDifficulty.Hard));
        _rounds.ReadScoresAsync(null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<QuizScoreLine>>([new QuizScoreLine(7, 5, 2, 4)]));

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        result.Value.Guess.Points.Should().Be(30);
        result.Value.AllTime.Should().Be(new QuizScoreLine(7, 35, 3, 5));
        result.Value.Recent.Should().Be(new QuizScoreLine(7, 30, 1, 1));
        await _rounds.Received(1).ReadScoresAsync(_time.GetUtcNow().AddDays(-7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Guess_RefusesASecondGuess_NamingTheFirst()
    {
        var round = Stored(QuizRounds.Round());
        round.Guess(7, 0, QuizRounds.AskedAt);

        var result = await Guess().Handle(new GuessQuizCommand(round.Id, 7, round.CorrectIndex), CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.AlreadyGuessed);
        result.Error.Message.Should().Contain("Latvia");
    }

    [Fact]
    public async Task Guess_RefusesOnceTheAnswerIsOut()
    {
        var round = Stored(QuizRounds.Round());
        round.Reveal(QuizRounds.AskedAt);

        (await Guess().Handle(new GuessQuizCommand(round.Id, 7, 0), CancellationToken.None)).Error.Code.Should().Be(QuizErrorCodes.AlreadyRevealed);
    }

    [Theory]
    [InlineData(1UL, false, true)]
    [InlineData(2UL, true, true)]
    [InlineData(2UL, false, false)]
    public async Task Reveal_IsForTheAskerAndAdmins(ulong userId, bool isAdmin, bool allowed)
    {
        var round = Stored(QuizRounds.Round(askedBy: 1));

        var result = await new RevealQuizRoundHandler(_rounds, _time).Handle(new RevealQuizRoundCommand(round.Id, userId, isAdmin), CancellationToken.None);

        result.IsSuccess.Should().Be(allowed);
        round.IsRevealed.Should().Be(allowed);
    }

    [Fact]
    public async Task RevealDue_ShowsEachAnswer_AndMarksEvenTheOnesItCannotShow()
    {
        var posted = QuizRounds.Round();
        posted.AttachMessage(555);
        var neverPosted = QuizRounds.Round();
        _rounds.ReadDueAsync(Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizRound>>([posted, neverPosted]));
        var messages = Substitute.For<IAiQuizMessages>();
        messages.ShowAnswerAsync(Arg.Any<AiQuizRound>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var result = await new RevealDueQuizRoundsHandler(_rounds, messages, _time, NullLogger<RevealDueQuizRoundsHandler>.Instance)
            .Handle(new RevealDueQuizRoundsCommand(), CancellationToken.None);

        result.Value.Should().Be(2);
        posted.IsRevealed.Should().BeTrue("a message that cannot be edited is not tried every minute");
        neverPosted.IsRevealed.Should().BeTrue();
        await messages.Received(1).ShowAnswerAsync(posted, Arg.Any<CancellationToken>());
        await messages.DidNotReceive().ShowAnswerAsync(neverPosted, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RankOf_SharesRanksOnTies()
    {
        IReadOnlyList<QuizScoreLine> scores = [new(1, 9, 4, 5), new(2, 9, 5, 6), new(3, 4, 2, 2)];

        ReadQuizLeaderboardHandler.RankOf(scores, 2)!.Value.Rank.Should().Be(1);
        ReadQuizLeaderboardHandler.RankOf(scores, 3)!.Value.Rank.Should().Be(3);
        ReadQuizLeaderboardHandler.RankOf(scores, 4).Should().BeNull();
    }

    [Fact]
    public async Task RateRun_RatesOnlyPicturesWithoutACurrentRating_WithinItsShare()
    {
        var index = Substitute.For<IKnowledgeIndex>();
        var items = Substitute.For<IAiQuizItemRepository>();
        var chat = Substitute.For<IChatModelClient>();
        var catalog = Substitute.For<IChatModelCatalog>();
        var budget = Substitute.For<IAiBudgetRepository>();
        var ai = new AiConfiguration { Active = true };

        var rated = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.");
        var unrated = QuizRounds.Picture("Estonian snow poles are striped red and white, and stand on both sides.");
        var heading = QuizRounds.Picture("Bollards");
        var noCountry = QuizRounds.Picture("A clue long enough to count as one, from no country the table knows.", country: null);
        index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([rated, unrated, heading, noCountry]));
        items.ReadContentHashesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string> { [rated.Id] = QuizPictureRater.ContentHashOf(rated) }));
        catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>([Model]));
        budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
        chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse("Country shown: no\nCountry: no\nRegion: no\nClue: no", Model, new AiTokenUsage(1, 1)))));

        var rater = new QuizPictureRater(chat, catalog, Substitute.For<IImageRelay>(), Substitute.For<IInsetMapDetector>(), budget, items, _rounds,
            new KnownPlaceDirectory(Substitute.For<IPlaceDirectory>()), Options.Create(ai), Options.Create(_settings), _time, NullLogger<QuizPictureRater>.Instance);
        index.ListCountriesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["estonia"]));
        var countries = new KnowledgeCountryDirectory(index, Options.Create(new AiRetrievalConfiguration()), TimeProvider.System,
            NullLogger<KnowledgeCountryDirectory>.Instance);
        var draw = new QuizPictureDraw(index, items, countries, rater);
        var result = await new RateQuizPicturesHandler(draw, rater, Options.Create(ai), Options.Create(_settings), NullLogger<RateQuizPicturesHandler>.Instance)
            .Handle(new RateQuizPicturesCommand(), CancellationToken.None);

        result.Value.Should().Be(new QuizRatingReport(1, 1, 0, 0, 0, false, false));
        await items.Received(1).ReplaceAsync(Arg.Is<AiQuizItem>(item => item.ChunkId == unrated.Id && item.Questions.Count == 0), Arg.Any<CancellationToken>());
        await budget.Received(1).TryReserveRequestsAsync(Arg.Any<DateOnly>(), 1, ai.OpenRouter.DailyRequestBudget * 20 / 100, Arg.Any<CancellationToken>());
        await index.Received().SampleAsync(Arg.Is<KnowledgeSample>(sample => sample.Country == "estonia"), Arg.Any<CancellationToken>());
    }

    private AiQuizRound Stored(AiQuizRound round)
    {
        _rounds.ReadAsync(round.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizRound?>(round));
        return round;
    }

    private GuessQuizHandler Guess() => new(_rounds, _items, _practice, Options.Create(_settings), _time);
}
