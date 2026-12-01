using Configuration;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>Who ended a linking request by canceling it.</summary>
public enum AccountLinkingCanceledBy
{
    /// <summary>An admin (dashboard, slash command or the request's button); the member is told by DM.</summary>
    Admin,

    /// <summary>The member themselves; no DM, they know.</summary>
    Member,
}

/// <param name="KnownAdminMessageId">
/// The admin-channel message the caller knows (the one whose button was pressed), deleted when the request
/// has no recorded message id (requests made before #539).
/// </param>
public sealed record CancelAccountLinkingCommand(
    ulong DiscordUserId,
    string GeoGuessrUserId,
    AccountLinkingCanceledBy CanceledBy,
    ulong? KnownAdminMessageId = null) : ICommand<Result<MemberDmOutcome>>;

public sealed partial class CancelAccountLinkingHandler(
    IAccountLinkingRequestRepository requests,
    IDiscordMessageAccess messages,
    IDiscordDirectMessageAccess directMessages,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingOptions,
    ILogger<CancelAccountLinkingHandler> logger)
    : IRequestHandler<CancelAccountLinkingCommand, Result<MemberDmOutcome>>
{
    internal const string CanceledByAdminMessage =
        "Your GeoGuessr account linking request was canceled by an admin. " +
        "You can start a new one with `/gg-account link` if you wish.";

    /// <returns>Whether the member was told by DM (#545); <see cref="MemberDmOutcome.NotSent"/> when they canceled.</returns>
    public async Task<Result<MemberDmOutcome>> Handle(CancelAccountLinkingCommand request, CancellationToken cancellationToken)
    {
        var linkingRequest = await requests
            .ReadRequestAsync(request.DiscordUserId, request.GeoGuessrUserId, cancellationToken)
            .ConfigureAwait(false);

        if (linkingRequest is null)
        {
            return Error.NotFound(
                "account_linking.request_not_found",
                "There was no account-linking request for the given accounts.");
        }

        requests.DeleteRequest(linkingRequest);
        LogRequestCanceled(request.DiscordUserId, request.GeoGuessrUserId, request.CanceledBy);

        await AccountLinkingAdminMessage
            .DeleteAsync(
                messages,
                accountLinkingOptions.Value.AdminChannelId,
                linkingRequest.AdminMessageId,
                request.KnownAdminMessageId,
                request.DiscordUserId,
                logger,
                cancellationToken)
            .ConfigureAwait(false);

        return request.CanceledBy == AccountLinkingCanceledBy.Admin
            ? await TellMemberAsync(request.DiscordUserId, cancellationToken).ConfigureAwait(false)
            : MemberDmOutcome.NotSent;
    }

    private async Task<MemberDmOutcome> TellMemberAsync(ulong discordUserId, CancellationToken cancellationToken)
    {
        var sent = await directMessages
            .SendDirectMessageAsync(discordUserId, CanceledByAdminMessage, cancellationToken)
            .ConfigureAwait(false);
        if (sent.IsFailure)
        {
            // The cancellation stands; the member only misses being told.
            LogCancellationDmFailed(discordUserId, sent.Error.Code, sent.Error.Message);
        }

        return MemberDm.OutcomeOf(sent);
    }

    [LoggerMessage(LogLevel.Information,
        "The account linking request of Discord user {DiscordUserId} for GeoGuessr user {GeoGuessrUserId} was canceled by {CanceledBy}.")]
    partial void LogRequestCanceled(ulong discordUserId, string geoGuessrUserId, AccountLinkingCanceledBy canceledBy);

    [LoggerMessage(LogLevel.Warning,
        "Could not tell Discord user {DiscordUserId} by DM that an admin canceled their account linking request ({ErrorCode}: {ErrorDescription}).")]
    partial void LogCancellationDmFailed(ulong discordUserId, string errorCode, string errorDescription);
}
