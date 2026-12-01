using Configuration;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// Expires every pending linking request older than
/// <see cref="GeoGuessrAccountLinkingConfiguration.RequestLifetimeDays"/> (#546), each through an
/// <see cref="ExpireAccountLinkingRequestCommand"/> of its own so one failure leaves the others' expiry saved.
/// Does nothing while <see cref="GeoGuessrAccountLinkingConfiguration.ExpireStaleRequests"/> is off.
/// </summary>
/// <returns>How many requests expired.</returns>
public sealed record ExpireStaleAccountLinkingRequestsCommand : ICommand<int>;

public sealed partial class ExpireStaleAccountLinkingRequestsHandler(
    IAccountLinkingRequestRepository requests,
    ISender mediator,
    TimeProvider timeProvider,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingOptions,
    ILogger<ExpireStaleAccountLinkingRequestsHandler> logger)
    : IRequestHandler<ExpireStaleAccountLinkingRequestsCommand, int>
{
    public async Task<int> Handle(ExpireStaleAccountLinkingRequestsCommand request, CancellationToken cancellationToken)
    {
        var options = accountLinkingOptions.Value;
        if (!options.ExpireStaleRequests)
        {
            return 0;
        }

        var cutoff = timeProvider.GetUtcNow() - options.RequestLifetime;
        var stale = await requests.ReadRequestsCreatedBeforeAsync(cutoff, cancellationToken).ConfigureAwait(false);

        var expired = 0;
        foreach (var linkingRequest in stale)
        {
            try
            {
                var result = await mediator
                    .Send(new ExpireAccountLinkingRequestCommand(linkingRequest.DiscordUserId, linkingRequest.GeoGuessrUserId),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    expired++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogExpireFailed(ex, linkingRequest.DiscordUserId, linkingRequest.GeoGuessrUserId);
            }
        }

        return expired;
    }

    [LoggerMessage(LogLevel.Error,
        "Expiring the account linking request of Discord user {DiscordUserId} for GeoGuessr user {GeoGuessrUserId} failed.")]
    partial void LogExpireFailed(Exception ex, ulong discordUserId, string geoGuessrUserId);
}
