using Constants;
using MediatR;
using Microsoft.Extensions.Logging;
using Quartz;
using QuartzExtensions;
using UseCases.UseCases.GeoGuessrAccountLinking;

namespace Infrastructure.InputAdapters.Jobs;

/// <summary>Expires pending account-linking requests nobody completed in time (#546).</summary>
[DisallowConcurrentExecution]
[ConfiguredCronJob(ConfigKeys.AccountLinkingExpiryCronScheduleConfigurationKey)]
public partial class AccountLinkingRequestExpiryJob(
    ISender mediator,
    ILogger<AccountLinkingRequestExpiryJob> logger) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        try
        {
            var expired = await mediator
                .Send(new ExpireStaleAccountLinkingRequestsCommand(), cancellationToken)
                .ConfigureAwait(false);

            if (expired > 0)
            {
                LogExpired(logger, expired);
            }
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Information, "Expired {RequestCount} stale account linking request(s).")]
    static partial void LogExpired(ILogger<AccountLinkingRequestExpiryJob> logger, int requestCount);

    [LoggerMessage(LogLevel.Error, "Failed to expire stale account linking requests.")]
    static partial void LogFailed(ILogger<AccountLinkingRequestExpiryJob> logger, Exception ex);
}
