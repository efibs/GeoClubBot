using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>
/// Whether a quiz series may be running (#576), so the job that moves series on reads the database only
/// then. Set when one starts; cleared when a look finds none running. True at start-up, so a series
/// running before a restart is carried on.
/// </summary>
public sealed class QuizSeriesActivity
{
    private volatile bool _mayBeRunning = true;

    public bool MayBeRunning => _mayBeRunning;

    public void Started() => _mayBeRunning = true;

    public void NoneRunning() => _mayBeRunning = false;
}

/// <param name="Series">The series started.</param>
/// <param name="First">Its first question, open now, to be posted by the caller.</param>
/// <param name="Asked">The questions the member asked for; more than <see cref="AiQuizSeries.QuestionCount"/> when fewer pictures fit.</param>
public sealed record QuizSeriesStart(AiQuizSeries Series, AiQuizRound First, int Asked);

/// <summary>
/// Starts a series of quiz questions in a channel (#576). Every question is drawn now, never the same
/// picture twice, with the filters of a single question; the first is asked at once and the rest wait,
/// queued. One series runs per channel at a time.
/// </summary>
public sealed record StartQuizSeriesCommand(
    ulong ChannelId,
    ulong UserId,
    int Count,
    string? Country = null,
    bool LesserKnownOnly = false,
    AiQuizDifficulty? Difficulty = null,
    AiQuizTopic? Topic = null,
    bool WhichOne = false) : ICommand<Result<QuizSeriesStart>>;

public sealed partial class StartQuizSeriesHandler(
    IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>> drawQuestion,
    IAiQuizSeriesRepository series,
    QuizSeriesActivity activity,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<StartQuizSeriesHandler> logger)
    : IRequestHandler<StartQuizSeriesCommand, Result<QuizSeriesStart>>
{
    public async Task<Result<QuizSeriesStart>> Handle(StartQuizSeriesCommand request, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;
        var running = await series.ReadRunningAsync(cancellationToken).ConfigureAwait(false);
        if (running.Any(other => other.ChannelId == request.ChannelId))
        {
            return Error.Conflict(QuizErrorCodes.SeriesRunning,
                "A quiz series is already running in this channel. Wait for its scoreboard, or have its starter or an admin stop it.");
        }

        var wanted = Math.Clamp(request.Count, 2, Math.Max(2, settings.Series.MaxQuestions));
        var drawn = new List<AiQuizRound>(wanted);
        var excluded = new HashSet<Guid>();
        Error? failure = null;
        while (drawn.Count < wanted)
        {
            var result = await drawQuestion.Handle(
                    new StartQuizRoundCommand(request.ChannelId, request.UserId, request.Country, request.LesserKnownOnly, request.Difficulty,
                        request.Topic, excluded, request.WhichOne),
                    cancellationToken)
                .ConfigureAwait(false);

            // Nothing more fits: the series asks what was found. Each draw may rate a picture on the spot,
            // so it stops at the first that finds none rather than paying for every question left.
            if (result.IsFailure)
            {
                failure = result.Error;
                break;
            }

            drawn.Add(result.Value);
            excluded.Add(result.Value.ChunkId);
        }

        if (drawn.Count == 0)
        {
            return failure ?? Error.NotFound(QuizErrorCodes.NotReady, "No picture is ready for that choice yet.");
        }

        var now = timeProvider.GetUtcNow();
        var perQuestion = TimeSpan.FromSeconds(Math.Max(1, settings.Series.QuestionSeconds));
        var started = AiQuizSeries.Create(request.ChannelId, request.UserId, drawn.Count, perQuestion, now);
        series.Add(started);
        for (var i = 0; i < drawn.Count; i++)
        {
            drawn[i].JoinSeries(started.Id, i + 1, drawn.Count);
        }

        drawn[0].Open(now, perQuestion, StartQuizRoundHandler.SpeedOf(settings));
        activity.Started();
        LogStarted(logger, started.Id, drawn.Count, wanted, request.ChannelId);
        return new QuizSeriesStart(started, drawn[0], wanted);
    }

    [LoggerMessage(LogLevel.Information, "Quiz: series {SeriesId} started with {Drawn} of {Wanted} questions in channel {ChannelId}.")]
    static partial void LogStarted(ILogger logger, Guid seriesId, int drawn, int wanted, ulong channelId);
}

/// <summary>
/// Moves every running series on (#576), run every few seconds: a question whose time is up is
/// revealed, and the next is posted; after the last, the series ends with its scoreboard. A question
/// revealed early (its asker's or an admin's 👁️) is followed at once. Kept in the database, so a restart
/// carries a series on.
/// </summary>
public sealed record AdvanceQuizSeriesCommand : ICommand<Result<int>>;

public sealed partial class AdvanceQuizSeriesHandler(
    IAiQuizSeriesRepository series,
    IAiQuizRoundRepository rounds,
    IAiQuizMessages messages,
    QuizSeriesActivity activity,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<AdvanceQuizSeriesHandler> logger)
    : IRequestHandler<AdvanceQuizSeriesCommand, Result<int>>
{
    public async Task<Result<int>> Handle(AdvanceQuizSeriesCommand request, CancellationToken cancellationToken)
    {
        if (!activity.MayBeRunning)
        {
            return 0;
        }

        var running = await series.ReadRunningAsync(cancellationToken).ConfigureAwait(false);
        if (running.Count == 0)
        {
            activity.NoneRunning();
            return 0;
        }

        var now = timeProvider.GetUtcNow();
        var moved = 0;
        foreach (var current in running)
        {
            if (await AdvanceAsync(current, now, cancellationToken).ConfigureAwait(false))
            {
                moved++;
            }
        }

        return moved;
    }

    private async Task<bool> AdvanceAsync(AiQuizSeries current, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var questions = await rounds.ReadSeriesAsync(current.Id, cancellationToken).ConfigureAwait(false);
        if (questions.FirstOrDefault(round => !round.IsQueued && !round.IsRevealed) is { } open)
        {
            if (open.RevealAtUtc > now)
            {
                return false;
            }

            open.Reveal(now);
            if (open.MessageId is not null && !await messages.ShowAnswerAsync(open, cancellationToken).ConfigureAwait(false))
            {
                LogNotShown(logger, open.Id, current.Id);
            }
        }

        if (questions.FirstOrDefault(round => round.IsQueued) is { } next)
        {
            next.Open(now, TimeSpan.FromSeconds(current.QuestionSeconds), StartQuizRoundHandler.SpeedOf(configuration.Value));

            // A question whose post failed still runs its time, and is revealed with nothing to show it in.
            if (await messages.PostRoundAsync(next, cancellationToken).ConfigureAwait(false) is { } messageId)
            {
                next.AttachMessage(messageId);
            }
            else
            {
                LogNotPosted(logger, next.Id, current.Id);
            }

            return true;
        }

        current.End(now);
        await messages.PostSeriesEndAsync(QuizSeriesScoreboard.Of(current, questions), cancellationToken).ConfigureAwait(false);
        LogEnded(logger, current.Id);
        return true;
    }

    [LoggerMessage(LogLevel.Warning, "Quiz: the answer of round {RoundId} of series {SeriesId} could not be shown.")]
    static partial void LogNotShown(ILogger logger, Guid roundId, Guid seriesId);

    [LoggerMessage(LogLevel.Warning, "Quiz: round {RoundId} of series {SeriesId} could not be posted.")]
    static partial void LogNotPosted(ILogger logger, Guid roundId, Guid seriesId);

    [LoggerMessage(LogLevel.Information, "Quiz: series {SeriesId} ended.")]
    static partial void LogEnded(ILogger logger, Guid seriesId);
}

/// <summary>
/// Stops a running series (#576) at its asker's or an admin's word: the open question is revealed, the
/// ones not yet posted are dropped, and the scoreboard of what was asked is posted.
/// </summary>
/// <param name="IsAdmin">Whether the member may stop any series.</param>
public sealed record StopQuizSeriesCommand(Guid SeriesId, ulong UserId, bool IsAdmin) : ICommand<Result<QuizSeriesScoreboard>>;

public sealed class StopQuizSeriesHandler(
    IAiQuizSeriesRepository series,
    IAiQuizRoundRepository rounds,
    IAiQuizMessages messages,
    TimeProvider timeProvider)
    : IRequestHandler<StopQuizSeriesCommand, Result<QuizSeriesScoreboard>>
{
    public async Task<Result<QuizSeriesScoreboard>> Handle(StopQuizSeriesCommand request, CancellationToken cancellationToken)
    {
        var current = await series.ReadAsync(request.SeriesId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Error.NotFound(QuizErrorCodes.SeriesNotFound, "That quiz series is gone.");
        }

        if (!current.IsRunning)
        {
            return Error.Conflict(QuizErrorCodes.SeriesNotFound, "That quiz series is over already.");
        }

        if (!request.IsAdmin && current.AskedByUserId != request.UserId)
        {
            return Error.Validation(QuizErrorCodes.NotYoursToStop, "Only whoever started this series, or an admin, can stop it.");
        }

        var now = timeProvider.GetUtcNow();
        var questions = await rounds.ReadSeriesAsync(current.Id, cancellationToken).ConfigureAwait(false);
        foreach (var open in questions.Where(round => !round.IsQueued && round.Reveal(now)))
        {
            if (open.MessageId is not null)
            {
                await messages.ShowAnswerAsync(open, cancellationToken).ConfigureAwait(false);
            }
        }

        rounds.Remove(questions.Where(round => round.IsQueued));
        current.End(now, request.UserId);

        var scoreboard = QuizSeriesScoreboard.Of(current, questions);
        await messages.PostSeriesEndAsync(scoreboard, cancellationToken).ConfigureAwait(false);
        return scoreboard;
    }
}
