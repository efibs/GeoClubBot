using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>
/// Posts the day's quiz question (#577) in <c>AI:Quiz:Daily:ChannelId</c>: drawn at medium, easy when no
/// medium question is ready, from the whole pool. It stays open until the next is due, so everyone gets the
/// day, and scores in full whenever it is answered. Once a day: a day whose question was posted is skipped.
/// </summary>
public sealed record PostDailyQuizCommand : ICommand<Result<AiQuizRound>>;

public static class QuizDailyErrorCodes
{
    public const string Off = "ai.quiz_daily_off";
    public const string AlreadyPosted = "ai.quiz_daily_already_posted";
    public const string NotPosted = "ai.quiz_daily_not_posted";
}

public sealed partial class PostDailyQuizHandler(
    IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>> drawQuestion,
    IAiQuizRoundRepository rounds,
    IAiQuizMessages messages,
    IQuizDailySchedule schedule,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<PostDailyQuizHandler> logger)
    : IRequestHandler<PostDailyQuizCommand, Result<AiQuizRound>>
{
    /// <summary>The asker of a daily question: nobody, so only admins may reveal it early.</summary>
    public const ulong NoAsker = 0;

    public async Task<Result<AiQuizRound>> Handle(PostDailyQuizCommand request, CancellationToken cancellationToken)
    {
        if (configuration.Value.Daily.ChannelId is not { } channelId)
        {
            return Error.Validation(QuizDailyErrorCodes.Off, "The daily quiz question is off: no channel is set for it.");
        }

        var now = timeProvider.GetUtcNow();
        var day = schedule.DayOf(now);
        if (await rounds.HasDailyAsync(day, cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(QuizDailyErrorCodes.AlreadyPosted, $"The daily question of {day:yyyy-MM-dd} is posted already.");
        }

        var drawn = await drawQuestion.Handle(new StartQuizRoundCommand(channelId, NoAsker, Difficulty: AiQuizDifficulty.Medium), cancellationToken)
            .ConfigureAwait(false);
        if (drawn.IsFailure && drawn.Error.Code == QuizErrorCodes.NotReady)
        {
            drawn = await drawQuestion.Handle(new StartQuizRoundCommand(channelId, NoAsker, Difficulty: AiQuizDifficulty.Easy), cancellationToken)
                .ConfigureAwait(false);
        }

        if (drawn.IsFailure)
        {
            return drawn.Error;
        }

        var round = drawn.Value;
        round.MakeDaily(day, schedule.NextAfter(now));

        // A question whose post failed is kept all the same, so the day is not drawn twice; it is revealed
        // with nothing to show it in.
        if (await messages.PostRoundAsync(round, cancellationToken).ConfigureAwait(false) is { } messageId)
        {
            round.AttachMessage(messageId);
        }
        else
        {
            LogNotPosted(logger, round.Id, channelId);
        }

        LogPosted(logger, day, round.Difficulty, channelId);
        return round;
    }

    [LoggerMessage(LogLevel.Information, "Quiz: daily question of {Day} posted ({Difficulty}) in channel {ChannelId}.")]
    static partial void LogPosted(ILogger logger, DateOnly day, AiQuizDifficulty difficulty, ulong channelId);

    [LoggerMessage(LogLevel.Warning, "Quiz: daily round {RoundId} could not be posted in channel {ChannelId}.")]
    static partial void LogNotPosted(ILogger logger, Guid roundId, ulong channelId);
}
