using Constants;
using Entities;
using MediatR;
using PasswordGenerator;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

public sealed record StartAccountLinkingCommand(ulong DiscordUserId, string GeoGuessrUserId) : ICommand<Result<string>>;

public sealed class StartAccountLinkingHandler(IAccountLinkingRequestRepository requests, TimeProvider timeProvider)
    : IRequestHandler<StartAccountLinkingCommand, Result<string>>
{
    private static readonly Password OneTimePasswordGenerator = new(
        includeLowercase: true,
        includeUppercase: true,
        includeNumeric: true,
        includeSpecial: false,
        passwordLength: StringLengthConstants.AccountLinkingRequestOneTimePasswordLength);

    public async Task<Result<string>> Handle(StartAccountLinkingCommand request, CancellationToken cancellationToken)
    {
        var existing = await requests
            .ReadRequestAsync(request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return Error.Conflict(
                "account_linking.in_progress",
                "You already have an open linking request. Cancel it first to start over.");
        }

        var oneTimePassword = OneTimePasswordGenerator.Next();

        var linkingRequest = GeoGuessrAccountLinkingRequest.Create(
            request.DiscordUserId, request.GeoGuessrUserId, oneTimePassword, timeProvider.GetUtcNow());

        requests.AddRequest(linkingRequest);

        return oneTimePassword;
    }
}
