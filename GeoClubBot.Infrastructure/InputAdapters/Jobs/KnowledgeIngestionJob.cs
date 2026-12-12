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
/// Indexes a bounded batch of due sources. Runs overnight and stops early when the daily allowance is
/// spent, so a full library is indexed over several nights rather than in one burst that would
/// exhaust the provider's quota and hammer the source sites. A run the embedding provider cut short is
/// run again later the same day by <see cref="KnowledgeIngestionRetryJob"/>.
/// </summary>
[DisallowConcurrentExecution]
[ConfiguredCronJob(ConfigKeys.AiIngestionCronScheduleConfigurationKey)]
public partial class KnowledgeIngestionJob(
    ISender mediator,
    IngestionRetryTracker tracker,
    IOptions<AiConfiguration> configuration,
    ILogger<KnowledgeIngestionJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        if (!configuration.Value.Active)
        {
            return;
        }

        await tracker.RunLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await mediator.Send(new IngestKnowledgeSourcesCommand(), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsSuccess)
            {
                tracker.RecordScheduledRun(result.Value);
                LogReport(logger, result.Value);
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

    /// <summary>Logs a run's report; shared with <see cref="KnowledgeIngestionRetryJob"/>.</summary>
    internal static void LogReport(ILogger logger, IngestionReport report)
    {
        LogCompleted(logger, report.Attempted, report.Ingested, report.Unchanged,
            report.Failed, report.Skipped, report.ChunksWritten);

        // By kind of trouble, because each calls for something different: a deleted guide for
        // nothing (it is rechecked, then dropped), a refusing host for patience, a failure for a
        // look at the warnings above. One "failed" count was all ten dead links ever showed.
        LogBreakdown(logger, report.Gone, report.NotPublic, report.TooLarge, report.HostRefused, report.Removed);

        if (report.BudgetExhausted)
        {
            LogBudgetExhausted(logger);
        }

        if (report.RateLimited)
        {
            LogRateLimited(logger);
        }

        if (report.EmbeddingFailed > 0 || report.EmbedderUnavailable)
        {
            LogEmbeddingFailed(logger, report.EmbeddingFailed, report.EmbedderUnavailable);
        }

        if (report.PicturesPaused)
        {
            LogPicturesPaused(logger, report.PicturesPostponed);
        }
    }

    [LoggerMessage(LogLevel.Information,
        "Ingestion run: {Attempted} attempted, {Ingested} indexed, {Unchanged} unchanged, {Failed} failed, {Skipped} skipped, {Chunks} chunk(s) written.")]
    static partial void LogCompleted(ILogger logger, int attempted, int ingested, int unchanged, int failed, int skipped, int chunks);

    [LoggerMessage(LogLevel.Information,
        "Ingestion run, by kind: {Gone} deleted upstream, {NotPublic} no longer shared, {TooLarge} too large to export, {HostRefused} left for a later run because their site refused requests, {Removed} removed from the index.")]
    static partial void LogBreakdown(ILogger logger, int gone, int notPublic, int tooLarge, int hostRefused, int removed);

    [LoggerMessage(LogLevel.Warning, "Ingestion stopped early: the daily AI request allowance is spent.")]
    static partial void LogBudgetExhausted(ILogger logger);

    [LoggerMessage(LogLevel.Warning,
        "Ingestion stopped early: the AI provider kept rate-limiting after its window was waited out.")]
    static partial void LogRateLimited(ILogger logger);

    [LoggerMessage(LogLevel.Warning,
        "Ingestion left {Sources} source(s) for a later run because the embedding provider failed on its side; stopped early: {Stopped}.")]
    static partial void LogEmbeddingFailed(ILogger logger, int sources, bool stopped);

    [LoggerMessage(LogLevel.Warning,
        "Ingestion indexed text only once the embedding provider failed on pictures, which stay owed; {Postponed} source(s) due only for pictures were left for a later run.")]
    static partial void LogPicturesPaused(ILogger logger, int postponed);

    [LoggerMessage(LogLevel.Error, "Failed to run AI knowledge ingestion.")]
    static partial void LogFailed(ILogger<KnowledgeIngestionJob> logger, Exception ex);
}
