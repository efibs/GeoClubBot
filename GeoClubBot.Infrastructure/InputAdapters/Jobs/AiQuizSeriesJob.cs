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
/// Moves running quiz series on (#576): a question whose time is up is revealed and the next posted. Runs
/// every few seconds, since a series question is open for a minute; it reads nothing while no series runs.
/// </summary>
[DisallowConcurrentExecution]
[ConfiguredCronJob(ConfigKeys.AiQuizSeriesCronScheduleConfigurationKey)]
public partial class AiQuizSeriesJob(
    ISender mediator,
    QuizSeriesActivity activity,
    IOptions<AiConfiguration> configuration,
    IOptions<AiQuizConfiguration> quiz,
    ILogger<AiQuizSeriesJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        if (!activity.MayBeRunning || !configuration.Value.Active || !quiz.Value.Enabled)
        {
            return;
        }

        try
        {
            await mediator.Send(new AdvanceQuizSeriesCommand(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Error, "Failed to move quiz series on.")]
    static partial void LogFailed(ILogger logger, Exception ex);
}
