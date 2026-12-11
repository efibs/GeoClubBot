using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>Quiz series (#576): drawn up front, moved on question by question, stopped at the starter's word.</summary>
public sealed class QuizSeriesHandlersTests
{
    private const ulong Channel = 100;
    private const ulong Starter = 1;

    private readonly IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>> _draw =
        Substitute.For<IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>>>();

    private readonly IAiQuizSeriesRepository _series = Substitute.For<IAiQuizSeriesRepository>();
    private readonly IAiQuizRoundRepository _rounds = Substitute.For<IAiQuizRoundRepository>();
    private readonly IAiQuizMessages _messages = Substitute.For<IAiQuizMessages>();
    private readonly QuizSeriesActivity _activity = new();
    private readonly FakeTimeProvider _time = new(QuizRounds.AskedAt);
    private readonly AiQuizConfiguration _settings = new();
    private readonly List<AiQuizSeries> _running = [];
    private readonly List<StartQuizRoundCommand> _draws = [];

    public QuizSeriesHandlersTests()
    {
        _series.ReadRunningAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<AiQuizSeries>>([.. _running]));
        _series.When(series => series.Add(Arg.Any<AiQuizSeries>())).Do(call => _running.Add(call.Arg<AiQuizSeries>()));
        _messages.ShowAnswerAsync(Arg.Any<AiQuizRound>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
        _messages.PostRoundAsync(Arg.Any<AiQuizRound>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<ulong?>(555));
        _messages.PostSeriesEndAsync(Arg.Any<QuizSeriesScoreboard>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
        _draw.Handle(Arg.Any<StartQuizRoundCommand>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var command = call.Arg<StartQuizRoundCommand>();
                _draws.Add(command with { ExcludedChunkIds = command.ExcludedChunkIds?.ToHashSet() });
                return Task.FromResult(Result<AiQuizRound>.Success(QuizRounds.Round(speed: new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50))));
            });
    }

    [Fact]
    public async Task Start_DrawsEveryQuestionUpFront_NeverThesamePictureTwice_AndAsksTheFirstAtOnce()
    {
        var result = await Start(new StartQuizSeriesCommand(Channel, Starter, 3, "Estonia", true, AiQuizDifficulty.Hard, AiQuizTopic.Bollards));

        var start = result.Value;
        start.Series.QuestionCount.Should().Be(3);
        start.Asked.Should().Be(3);
        _draws.Should().HaveCount(3);
        _draws.Should().AllSatisfy(draw =>
        {
            draw.Country.Should().Be("Estonia");
            draw.LesserKnownOnly.Should().BeTrue();
            draw.Difficulty.Should().Be(AiQuizDifficulty.Hard);
            draw.Topic.Should().Be(AiQuizTopic.Bollards);
        });
        _draws[0].ExcludedChunkIds.Should().BeEmpty();
        _draws[2].ExcludedChunkIds.Should().HaveCount(2, "each picture drawn is left out of the next draws");

        start.First.IsQueued.Should().BeFalse();
        start.First.SeriesPosition.Should().Be(1);
        start.First.SeriesSize.Should().Be(3);
        start.First.AskedAtUtc.Should().Be(_time.GetUtcNow());
        start.First.RevealAtUtc.Should().Be(_time.GetUtcNow().AddSeconds(60));
        start.First.Speed.Should().Be(new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50), "a series question scores in full for 30 s, half by its reveal");
    }

    [Fact]
    public async Task Start_AsksWhatWasFound_WhenFewerPicturesFit_AndStopsDrawingAtTheFirstMiss()
    {
        var calls = 0;
        _draw.Handle(Arg.Any<StartQuizRoundCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++calls <= 2
                ? Task.FromResult(Result<AiQuizRound>.Success(QuizRounds.Round()))
                : Task.FromResult(Result<AiQuizRound>.Failure(Error.NotFound(QuizErrorCodes.NotReady, "none"))));

        var result = await Start(new StartQuizSeriesCommand(Channel, Starter, 10));

        result.Value.Series.QuestionCount.Should().Be(2);
        result.Value.Asked.Should().Be(10);
        calls.Should().Be(3, "each draw may rate a picture on the spot, so one miss ends the drawing");
    }

    [Fact]
    public async Task Start_Fails_WhenNoPictureFits()
    {
        _draw.Handle(Arg.Any<StartQuizRoundCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiQuizRound>.Failure(Error.NotFound(QuizErrorCodes.NotReady, "none"))));

        var result = await Start(new StartQuizSeriesCommand(Channel, Starter, 5));

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        _running.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_IsRefused_WhileASeriesRunsInTheChannel_ButNotElsewhere()
    {
        _running.Add(AiQuizSeries.Create(Channel, 9, 5, TimeSpan.FromSeconds(60), QuizRounds.AskedAt));

        (await Start(new StartQuizSeriesCommand(Channel, Starter, 5))).Error.Code.Should().Be(QuizErrorCodes.SeriesRunning);
        (await Start(new StartQuizSeriesCommand(Channel + 1, Starter, 5))).IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(50, 20)]
    [InlineData(1, 2)]
    public async Task Start_KeepsTheCountWithinTheLimits(int asked, int drawn)
    {
        var result = await Start(new StartQuizSeriesCommand(Channel, Starter, asked));

        result.Value.Series.QuestionCount.Should().Be(drawn);
    }

    [Fact]
    public async Task Advance_LeavesAQuestionOpenUntilItsTimeIsUp()
    {
        var (_, questions) = await Started(3);
        _time.Advance(TimeSpan.FromSeconds(59));

        (await Advance()).Value.Should().Be(0);

        questions[0].IsRevealed.Should().BeFalse();
        await _messages.DidNotReceiveWithAnyArgs().PostRoundAsync(default!);
    }

    [Fact]
    public async Task Advance_RevealsTheQuestionWhoseTimeIsUp_AndPostsTheNext()
    {
        var (_, questions) = await Started(3);
        questions[0].AttachMessage(444);
        _time.Advance(TimeSpan.FromSeconds(61));

        (await Advance()).Value.Should().Be(1);

        questions[0].IsRevealed.Should().BeTrue();
        await _messages.Received(1).ShowAnswerAsync(questions[0], Arg.Any<CancellationToken>());
        questions[1].IsQueued.Should().BeFalse();
        questions[1].RevealAtUtc.Should().Be(_time.GetUtcNow().AddSeconds(60));
        questions[1].MessageId.Should().Be(555);
        await _messages.Received(1).PostRoundAsync(questions[1], Arg.Any<CancellationToken>());
        questions[2].IsQueued.Should().BeTrue();
    }

    [Fact]
    public async Task Advance_FollowsAQuestionRevealedEarly_AtOnce()
    {
        var (_, questions) = await Started(2);
        questions[0].Reveal(_time.GetUtcNow().AddSeconds(5));
        _time.Advance(TimeSpan.FromSeconds(6));

        await Advance();

        questions[1].IsQueued.Should().BeFalse();
        await _messages.DidNotReceive().ShowAnswerAsync(questions[0], Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Advance_EndsTheSeriesAfterItsLastQuestion_WithItsScoreboard()
    {
        var (series, questions) = await Started(2);
        questions[0].Guess(7, questions[0].CorrectIndex, _time.GetUtcNow().AddSeconds(5));
        _time.Advance(TimeSpan.FromSeconds(61));
        await Advance();
        questions[1].Guess(7, (questions[1].CorrectIndex + 1) % 4, _time.GetUtcNow().AddSeconds(5));
        questions[1].Guess(8, questions[1].CorrectIndex, _time.GetUtcNow().AddSeconds(5));
        _time.Advance(TimeSpan.FromSeconds(61));

        await Advance();

        series.IsRunning.Should().BeFalse();
        series.StoppedByUserId.Should().BeNull();
        questions[1].IsRevealed.Should().BeTrue();
        await _messages.Received(1).PostSeriesEndAsync(
            Arg.Is<QuizSeriesScoreboard>(board => board.Asked == 2 && board.Lines.Select(line => line.UserId).SequenceEqual(new ulong[] { 8, 7 })
                                                  && board.Lines[1].Points == 13 && board.Lines[1].Right == 1 && board.Lines[1].Answered == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Advance_ReadsNothing_OnceItFoundNoSeriesRunning()
    {
        (await Advance()).Value.Should().Be(0);
        _activity.MayBeRunning.Should().BeFalse();
        _series.ClearReceivedCalls();

        await Advance();

        await _series.DidNotReceiveWithAnyArgs().ReadRunningAsync();
    }

    [Fact]
    public async Task Stop_IsTheStartersOrAnAdmins()
    {
        var (series, _) = await Started(3);

        (await Stop(series, 9, isAdmin: false)).Error.Code.Should().Be(QuizErrorCodes.NotYoursToStop);
        series.IsRunning.Should().BeTrue();
        (await Stop(series, 9, isAdmin: true)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Stop_RevealsTheOpenQuestion_DropsTheQueuedOnes_AndPostsTheScoreboard()
    {
        var (series, questions) = await Started(3);
        questions[0].AttachMessage(444);

        var result = await Stop(series, Starter, isAdmin: false);

        result.Value.Asked.Should().Be(1);
        series.IsRunning.Should().BeFalse();
        series.StoppedByUserId.Should().Be(Starter);
        questions[0].IsRevealed.Should().BeTrue();
        await _messages.Received(1).ShowAnswerAsync(questions[0], Arg.Any<CancellationToken>());
        _rounds.Received(1).Remove(Arg.Is<IEnumerable<AiQuizRound>>(dropped => dropped.SequenceEqual(questions.Skip(1))));
        await _messages.Received(1).PostSeriesEndAsync(result.Value, Arg.Any<CancellationToken>());
        (await Stop(series, Starter, isAdmin: false)).IsFailure.Should().BeTrue("it is over already");
    }

    [Fact]
    public void AQueuedQuestion_CanBeNeitherGuessedNorRevealed()
    {
        var round = QuizRounds.Round();
        round.JoinSeries(Guid.NewGuid(), 2, 3);

        round.Guess(7, 0, QuizRounds.AskedAt).Should().BeNull();
        round.Reveal(QuizRounds.AskedAt).Should().BeFalse();
        round.Open(QuizRounds.AskedAt, TimeSpan.FromSeconds(60), null).Should().BeTrue();
        round.Open(QuizRounds.AskedAt, TimeSpan.FromSeconds(60), null).Should().BeFalse("it is asked already");
        round.Guess(7, 0, QuizRounds.AskedAt.AddSeconds(1)).Should().NotBeNull();
    }

    private async Task<(AiQuizSeries Series, IReadOnlyList<AiQuizRound> Questions)> Started(int count)
    {
        var drawn = new List<AiQuizRound>();
        _draw.Handle(Arg.Any<StartQuizRoundCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var round = QuizRounds.Round();
                drawn.Add(round);
                return Task.FromResult(Result<AiQuizRound>.Success(round));
            });
        var start = (await Start(new StartQuizSeriesCommand(Channel, Starter, count))).Value;
        _rounds.ReadSeriesAsync(start.Series.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AiQuizRound>>(drawn));
        _series.ReadAsync(start.Series.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizSeries?>(start.Series));
        return (start.Series, drawn);
    }

    private Task<Result<QuizSeriesStart>> Start(StartQuizSeriesCommand command) =>
        new StartQuizSeriesHandler(_draw, _series, _activity, Options.Create(_settings), _time, NullLogger<StartQuizSeriesHandler>.Instance)
            .Handle(command, CancellationToken.None);

    private Task<Result<int>> Advance()
    {
        // The repository reads running series only; an ended one drops out as the database's would.
        _running.RemoveAll(series => !series.IsRunning);
        return new AdvanceQuizSeriesHandler(_series, _rounds, _messages, _activity, Options.Create(_settings), _time,
                NullLogger<AdvanceQuizSeriesHandler>.Instance)
            .Handle(new AdvanceQuizSeriesCommand(), CancellationToken.None);
    }

    private Task<Result<QuizSeriesScoreboard>> Stop(AiQuizSeries series, ulong userId, bool isAdmin) =>
        new StopQuizSeriesHandler(_series, _rounds, _messages, _time).Handle(new StopQuizSeriesCommand(series.Id, userId, isAdmin), CancellationToken.None);
}
