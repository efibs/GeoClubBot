using Configuration;
using Constants;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Infrastructure.OutputAdapters.Scheduling;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>The daily quiz question (#577): once a day, medium else easy, open until the next, with a streak of days.</summary>
public sealed class QuizDailyTests
{
    private const ulong Channel = 555;
    private static readonly DateOnly Today = new(2026, 11, 21);

    private readonly IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>> _draw =
        Substitute.For<IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>>>();

    private readonly IAiQuizRoundRepository _rounds = Substitute.For<IAiQuizRoundRepository>();
    private readonly IAiQuizMessages _messages = Substitute.For<IAiQuizMessages>();
    private readonly IQuizDailySchedule _schedule = Substitute.For<IQuizDailySchedule>();
    private readonly FakeTimeProvider _time = new(QuizRounds.AskedAt);
    private readonly AiQuizConfiguration _settings = new() { Daily = { ChannelId = Channel } };
    private readonly List<StartQuizRoundCommand> _draws = [];

    public QuizDailyTests()
    {
        _schedule.DayOf(Arg.Any<DateTimeOffset>()).Returns(Today);
        _schedule.NextAfter(Arg.Any<DateTimeOffset>()).Returns(QuizRounds.AskedAt.AddDays(1));
        _messages.PostRoundAsync(Arg.Any<AiQuizRound>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<ulong?>(999));
        _draw.Handle(Arg.Any<StartQuizRoundCommand>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _draws.Add(call.Arg<StartQuizRoundCommand>());
                return Task.FromResult(Result<AiQuizRound>.Success(
                    QuizRounds.Round(channelId: Channel, speed: new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50))));
            });
    }

    [Fact]
    public async Task Post_DrawsAMediumQuestion_OpenUntilTheNextIsDue_ScoredInFullAllDay()
    {
        var result = await Post();

        _draws.Should().ContainSingle().Which.Should().Be(new StartQuizRoundCommand(Channel, PostDailyQuizHandler.NoAsker, Difficulty: AiQuizDifficulty.Medium));
        var round = result.Value;
        round.DailyDate.Should().Be(Today);
        round.RevealAtUtc.Should().Be(QuizRounds.AskedAt.AddDays(1));
        round.Speed.Should().BeNull("everyone gets the day, so a late answer scores in full");
        round.MessageId.Should().Be(999);
    }

    [Fact]
    public async Task Post_FallsBackToEasy_WhenNoMediumQuestionIsReady()
    {
        _draw.Handle(Arg.Is<StartQuizRoundCommand>(command => command.Difficulty == AiQuizDifficulty.Medium), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiQuizRound>.Failure(Error.NotFound(QuizErrorCodes.NotReady, "none"))));
        _draw.Handle(Arg.Is<StartQuizRoundCommand>(command => command.Difficulty == AiQuizDifficulty.Easy), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiQuizRound>.Success(QuizRounds.Round(difficulty: AiQuizDifficulty.Easy))));

        (await Post()).Value.Difficulty.Should().Be(AiQuizDifficulty.Easy);
    }

    [Fact]
    public async Task Post_IsOnceADay()
    {
        _rounds.HasDailyAsync(Today, Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        (await Post()).Error.Code.Should().Be(QuizDailyErrorCodes.AlreadyPosted);
        _draws.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_IsOff_WithoutAChannel()
    {
        _settings.Daily.ChannelId = null;

        (await Post()).Error.Code.Should().Be(QuizDailyErrorCodes.Off);
        _draws.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_KeepsTheDaysQuestion_WhenItCouldNotBePosted()
    {
        _messages.PostRoundAsync(Arg.Any<AiQuizRound>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<ulong?>(null));

        var result = await Post();

        result.Value.DailyDate.Should().Be(Today, "the day is not drawn twice");
        result.Value.MessageId.Should().BeNull();
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("R+ R+ R+", 3)]
    [InlineData("O. R+ R+", 2)]
    [InlineData("O+ R+ R+", 3)]
    [InlineData("O- R+ R+", 0)]
    [InlineData("R+ R- R+", 1)]
    [InlineData("R+ R. R+", 1)]
    [InlineData("R. R+ R+", 0)]
    public void DailyStreak_CountsDaysInARowAnsweredRight_WithTodaysOpenQuestionNotYetMissed(string days, int expected)
    {
        // Each day, newest first: R revealed or O open, then + right, - wrong, . not answered.
        var parsed = days.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(day => new AiQuizDailyStreak.Day(day[0] == 'R', day[1] switch { '+' => true, '-' => false, _ => null }));

        AiQuizDailyStreak.Of(parsed).Should().Be(expected);
    }

    [Fact]
    public void TheSchedule_ReadsTheDayAndTheNextPost_InItsTimeZone()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [ConfigKeys.AiQuizDailyCronScheduleConfigurationKey] = "0 0 18 * * ?",
            [ConfigKeys.AiQuizDailyTimeZoneConfigurationKey] = "Europe/Berlin"
        }).Build();
        var schedule = new CronQuizDailySchedule(configuration);

        // 23:30 UTC is already the next day in Berlin (UTC+1 in winter).
        var lateEvening = new DateTimeOffset(2026, 12, 11, 23, 30, 0, TimeSpan.Zero);
        schedule.DayOf(lateEvening).Should().Be(new DateOnly(2026, 12, 12));
        schedule.NextAfter(new DateTimeOffset(2026, 12, 11, 17, 0, 0, TimeSpan.Zero))
            .Should().Be(new DateTimeOffset(2026, 12, 12, 17, 0, 0, TimeSpan.Zero), "18:00 in Berlin is 17:00 UTC in winter");
    }

    private Task<Result<AiQuizRound>> Post() =>
        new PostDailyQuizHandler(_draw, _rounds, _messages, _schedule, Options.Create(_settings), _time, NullLogger<PostDailyQuizHandler>.Instance)
            .Handle(new PostDailyQuizCommand(), CancellationToken.None);
}
