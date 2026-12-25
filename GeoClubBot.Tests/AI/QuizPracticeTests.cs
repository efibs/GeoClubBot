using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Retrieval;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>Private practice (#579): misses come back after 1, 3, 7 and 21 days until learnt, scoring nothing.</summary>
public sealed class QuizPracticeTests
{
    private const ulong Member = 7;
    private static readonly DateTimeOffset Now = QuizRounds.AskedAt;

    private readonly IAiQuizPracticeRepository _practice = Substitute.For<IAiQuizPracticeRepository>();
    private readonly IAiQuizRoundRepository _rounds = Substitute.For<IAiQuizRoundRepository>();
    private readonly IAiQuizItemRepository _items = Substitute.For<IAiQuizItemRepository>();
    private readonly IAiQuizReportRepository _reports = Substitute.For<IAiQuizReportRepository>();
    private readonly IKnowledgeIndex _index = Substitute.For<IKnowledgeIndex>();
    private readonly IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>> _draw =
        Substitute.For<IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>>>();
    private readonly IInsetMapDetector _insetMaps = Substitute.For<IInsetMapDetector>();
    private readonly FakeTimeProvider _time = new(Now);

    public QuizPracticeTests()
    {
        _practice.ReadProgressAsync(Member, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new QuizPracticeProgress(1, 3, 2)));
        _practice.ReadDueAsync(Member, Arg.Any<DateTimeOffset>(), Arg.Any<string?>(), Arg.Any<AiQuizTopic?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizPracticeCard>>([]));
        _practice.ReadChunkIdsAsync(Member, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>()));
    }

    [Fact]
    public void ACard_ComesBackAfter1_3_7And21Days_ThenIsLearnt()
    {
        var card = AiQuizPracticeCard.Missed(Member, Guid.NewGuid(), AiQuizQuestionKind.Country, "Estonia", Now);
        card.DueAtUtc.Should().Be(Now.AddDays(1));

        var at = Now;
        foreach (var wait in new[] { 3, 7, 21 })
        {
            at = card.DueAtUtc;
            card.Answered(right: true, at);
            card.DueAtUtc.Should().Be(at.AddDays(wait));
            card.IsLearnt.Should().BeFalse();
        }

        card.Answered(right: true, card.DueAtUtc);
        card.IsLearnt.Should().BeTrue();
    }

    [Fact]
    public void AMiss_StartsTheCardAgainAtADay()
    {
        var card = AiQuizPracticeCard.Missed(Member, Guid.NewGuid(), AiQuizQuestionKind.Country, "Estonia", Now);
        card.Answered(right: true, Now.AddDays(1));
        card.Answered(right: true, Now.AddDays(4));

        card.Answered(right: false, Now.AddDays(11));

        card.Step.Should().Be(0);
        card.DueAtUtc.Should().Be(Now.AddDays(12));
    }

    [Fact]
    public async Task APublicMiss_JoinsTheQueue_WithTheQuestionsCountry()
    {
        var round = QuizRounds.Round();

        var card = await QuizPractice.RecordAsync(_practice, Member, round, right: false, Now, CancellationToken.None);

        card!.Country.Should().Be("Estonia", "a \"which country\" question's country is its answer");
        _practice.Received(1).Add(card);
    }

    [Fact]
    public async Task ARightAnswer_LeavesANewQuestionOut_AndAQueuedOneWaiting_UntilItIsDue()
    {
        var round = QuizRounds.Round();
        (await QuizPractice.RecordAsync(_practice, Member, round, right: true, Now, CancellationToken.None)).Should().BeNull();

        var card = AiQuizPracticeCard.Missed(Member, round.ChunkId, round.Kind, "Estonia", Now);
        _practice.ReadAsync(Member, round.ChunkId, round.Kind, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizPracticeCard?>(card));

        await QuizPractice.RecordAsync(_practice, Member, round, right: true, Now.AddHours(2), CancellationToken.None);
        card.Step.Should().Be(0, "answered before it was due, it keeps its wait");

        await QuizPractice.RecordAsync(_practice, Member, round, right: true, Now.AddDays(1), CancellationToken.None);
        card.Step.Should().Be(1);
    }

    [Fact]
    public void APracticeQuestion_IsAnsweredOnlyByItsMember_Once_AndTakesNoGuess()
    {
        var round = QuizRounds.Round();
        round.ForPractice(Member);

        round.Guess(Member, round.CorrectIndex, Now).Should().BeNull("practice scores nothing");
        round.AnswerPractice(Member + 1, round.CorrectIndex, Now).Should().BeNull();
        round.AnswerPractice(Member, round.CorrectIndex, Now).Should().BeTrue();
        round.IsRevealed.Should().BeTrue();
        round.AnswerPractice(Member, 0, Now).Should().BeNull();
        round.Guesses.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_AsksADueQuestionFirst()
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.");
        var card = AiQuizPracticeCard.Missed(Member, picture.Id, AiQuizQuestionKind.Country, "Estonia", Now.AddDays(-2));
        _practice.ReadDueAsync(Member, Now, null, null, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizPracticeCard>>([card]));
        _items.ReadQuestionAsync(picture.Id, AiQuizQuestionKind.Country, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiQuizItemQuestion?>(AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Easy)));
        _index.ReadChunksAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([picture]));

        var result = await Start();

        result.Value.IsReview.Should().BeTrue();
        result.Value.Round.ChunkId.Should().Be(picture.Id);
        result.Value.Round.PracticeUserId.Should().Be(Member);
        result.Value.Progress.Should().Be(new QuizPracticeProgress(1, 3, 2));
        _rounds.Received(1).Add(result.Value.Round);
        await _draw.DidNotReceiveWithAnyArgs().Handle(default!, default);
    }

    [Fact]
    public async Task Start_DropsADueQuestionWhosePictureIsGone_AndDrawsANewOne_NotMetInPracticeBefore()
    {
        var gone = AiQuizPracticeCard.Missed(Member, Guid.NewGuid(), AiQuizQuestionKind.Country, "Estonia", Now.AddDays(-2));
        _practice.ReadDueAsync(Member, Now, null, null, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizPracticeCard>>([gone]));
        var met = new HashSet<Guid> { gone.ChunkId };
        _practice.ReadChunkIdsAsync(Member, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlySet<Guid>>(met));
        _draw.Handle(Arg.Any<StartQuizRoundCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiQuizRound>.Success(QuizRounds.Round())));

        var result = await Start();

        _practice.Received(1).Remove(gone);
        result.Value.IsReview.Should().BeFalse();
        result.Value.Round.PracticeUserId.Should().Be(Member);
        await _draw.Received(1).Handle(Arg.Is<StartQuizRoundCommand>(command => command.ExcludedChunkIds == met && command.UserId == Member), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Answer_IsOnlyForThePractisingMember_AndMovesTheQueue()
    {
        var round = QuizRounds.Round();
        round.ForPractice(Member);
        _rounds.ReadAsync(round.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizRound?>(round));
        var handler = new AnswerQuizPracticeHandler(_rounds, _practice, _time);

        (await handler.Handle(new AnswerQuizPracticeCommand(round.Id, Member + 1, 0), CancellationToken.None))
            .Error.Code.Should().Be(QuizPracticeErrorCodes.NotYourPractice);

        var wrong = (round.CorrectIndex + 1) % 4;
        var outcome = (await handler.Handle(new AnswerQuizPracticeCommand(round.Id, Member, wrong), CancellationToken.None)).Value;

        outcome.Right.Should().BeFalse();
        outcome.Card!.DueAtUtc.Should().Be(Now.AddDays(1));
        (await handler.Handle(new AnswerQuizPracticeCommand(round.Id, Member, wrong), CancellationToken.None))
            .Error.Code.Should().Be(QuizErrorCodes.AlreadyGuessed);
    }

    private Task<Result<QuizPracticeQuestion>> Start() =>
        new StartQuizPracticeHandler(
                _draw,
                _practice,
                _rounds,
                _items,
                _reports,
                _index,
                _insetMaps,
                new KnowledgeCountryDirectory(_index, Options.Create(new AiRetrievalConfiguration()), _time, NullLogger<KnowledgeCountryDirectory>.Instance),
                Options.Create(new AiQuizConfiguration()),
                Options.Create(new AiConfiguration { Active = true }),
                _time,
                NullLogger<StartQuizPracticeHandler>.Instance)
            .Handle(new StartQuizPracticeCommand(100, Member), CancellationToken.None);
}
