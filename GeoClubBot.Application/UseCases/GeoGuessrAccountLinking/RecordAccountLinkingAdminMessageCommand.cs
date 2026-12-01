using MediatR;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// Remembers which message in the admins' channel announces a linking request, so the message can be
/// deleted when the request ends because the member left (#539).
/// </summary>
public sealed record RecordAccountLinkingAdminMessageCommand(ulong DiscordUserId, string GeoGuessrUserId, ulong MessageId)
    : ICommand<Result>;

public sealed class RecordAccountLinkingAdminMessageHandler(IAccountLinkingRequestRepository requests)
    : IRequestHandler<RecordAccountLinkingAdminMessageCommand, Result>
{
    public async Task<Result> Handle(RecordAccountLinkingAdminMessageCommand request, CancellationToken cancellationToken)
    {
        var linkingRequest = await requests
            .ReadForUpdateAsync(request.DiscordUserId, request.GeoGuessrUserId, cancellationToken)
            .ConfigureAwait(false);
        if (linkingRequest is null)
        {
            return Error.NotFound(
                "account_linking.request_not_found",
                "There was no account-linking request for the given accounts.");
        }

        linkingRequest.RecordAdminMessage(request.MessageId);
        return Result.Success();
    }
}
