using Configuration;
using Constants;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using QuartzExtensions;
using UseCases.UseCases.AI.Ingestion;

namespace Infrastructure.InputAdapters.Jobs;

/// <summary>
/// Runs indexing again later the same day when the embedding provider cut today's scheduled run short:
/// stopped it, rate-limited it, or left sources or pictures. At most
/// <c>AI:Ingestion:MaxRetryRunsPerDay</c> times, within the same share of the same day's allowance, so it
/// spends only what the scheduled run left. Does nothing on a day whose run went through, nor on one
/// whose run the bot did not see (it was restarted since).
/// </summary>
[DisallowConcurrentExecution]
[ConfiguredCronJob(ConfigKeys.AiIngestionRetryCronScheduleConfigurationKey)]
public partial class KnowledgeIngestionRetryJob(
    ISender mediator,
    IngestionRetryTracker tracker,
    IOptions<AiConfiguration> configuration,
    IOptions<AiIngestionConfiguration> ingestionConfiguration,
    ILogger<KnowledgeIngestionRetryJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        if (!configuration.Value.Active)
        {
            return;
        }

        // A scheduled run still going is not over yet, let alone cut short.
        if (!await tracker.RunLock.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!tracker.TryClaimRetry(ingestionConfiguration.Value.MaxRetryRunsPerDay))
            {
                return;
            }

            LogRetrying(logger);

            var result = await mediator.Send(new IngestKnowledgeSourcesCommand(), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsSuccess)
            {
                tracker.RecordRetry(result.Value);
                KnowledgeIngestionJob.LogReport(logger, result.Value);
            }
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
        finally
        {
            tracker.RunLock.Release();
        }
    }

    [LoggerMessage(LogLevel.Information,
        "Running ingestion again: the embedding provider cut today's earlier run short.")]
    static partial void LogRetrying(ILogger<KnowledgeIngestionRetryJob> logger);

    [LoggerMessage(LogLevel.Error, "Failed to run the AI knowledge ingestion retry.")]
    static partial void LogFailed(ILogger<KnowledgeIngestionRetryJob> logger, Exception ex);
}
