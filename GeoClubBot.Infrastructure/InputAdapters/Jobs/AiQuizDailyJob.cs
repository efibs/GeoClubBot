using Configuration;
using Constants;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using QuartzExtensions;
using UseCases.UseCases.AI.Quiz;

namespace Infrastructure.InputAdapters.Jobs;

/// <summary>
/// Posts the daily quiz question (#577) on <c>AI:QuizDailySchedule</c> in <c>AI:QuizDailyTimeZone</c>. The
/// one before is revealed by the reveal job as this is due. Nothing while no channel is set.
/// </summary>
[DisallowConcurrentExecution]
[ConfiguredCronJob(ConfigKeys.AiQuizDailyCronScheduleConfigurationKey, ConfigKeys.AiQuizDailyTimeZoneConfigurationKey)]
public partial class AiQuizDailyJob(
    ISender mediator,
    IOptions<AiConfiguration> configuration,
    IOptions<AiQuizConfiguration> quiz,
    ILogger<AiQuizDailyJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        if (!configuration.Value.Active || !quiz.Value.Enabled || quiz.Value.Daily.ChannelId is null)
        {
            return;
        }

        try
        {
            var result = await mediator.Send(new PostDailyQuizCommand(), cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                LogNotPosted(logger, result.Error.Code, result.Error.Message);
            }
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Quiz: the daily question was not posted ({Code}): {Reason}")]
    static partial void LogNotPosted(ILogger logger, string code, string reason);

    [LoggerMessage(LogLevel.Error, "Failed to post the daily quiz question.")]
    static partial void LogFailed(ILogger logger, Exception ex);
}
