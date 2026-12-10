using Constants;
using MediatR;
using Microsoft.Extensions.Logging;
using Quartz;
using QuartzExtensions;
using UseCases.UseCases.ReleaseNotes;

namespace Infrastructure.InputAdapters.Jobs;

/// <summary>Drafts the running version's release notes when it has none, and retries what failed (#573).</summary>
[DisallowConcurrentExecution]
[ConfiguredCronJob(ConfigKeys.ReleaseNotesCronScheduleConfigurationKey)]
public partial class ReleaseNotesJob(ISender mediator, ILogger<ReleaseNotesJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        try
        {
            await mediator.Send(new PrepareReleaseNotesCommand(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Error, "Failed to prepare the release notes.")]
    static partial void LogFailed(ILogger<ReleaseNotesJob> logger, Exception ex);
}
