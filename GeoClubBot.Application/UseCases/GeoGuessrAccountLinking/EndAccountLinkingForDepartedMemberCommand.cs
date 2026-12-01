using Configuration;
using Entities.Events;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// Ends everything account linking holds for a Discord user who is no longer on the server (#539):
/// their pending linking request is deleted along with its message in the admins' channel, and an
/// existing link is removed (which, through <c>AccountUnlinkedEvent</c>, archives their private channel, #544).
/// Sent when Discord reports the leave, and by <see cref="CompleteAccountLinkingHandler"/> when it finds
/// the member gone because that report was missed.
/// </summary>
/// <param name="KnownAdminMessageId">
/// The request's admin-channel message as the caller knows it, used when none was recorded on the request.
/// </param>
public sealed record EndAccountLinkingForDepartedMemberCommand(ulong DiscordUserId, ulong? KnownAdminMessageId = null)
    : ICommand<Result>;

public sealed partial class EndAccountLinkingForDepartedMemberHandler(
    IAccountLinkingRequestRepository requests,
    IGeoGuessrUserRepository users,
    IDiscordMessageAccess messages,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingOptions,
    ILogger<EndAccountLinkingForDepartedMemberHandler> logger)
    : IRequestHandler<EndAccountLinkingForDepartedMemberCommand, Result>
{
    public async Task<Result> Handle(EndAccountLinkingForDepartedMemberCommand request, CancellationToken cancellationToken)
    {
        var pending = await requests
            .ReadRequestAsync(request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);
        if (pending is not null)
        {
            requests.DeleteRequest(pending);
            LogPendingRequestCanceled(request.DiscordUserId, pending.GeoGuessrUserId);
            await AccountLinkingAdminMessage
                .DeleteAsync(
                    messages,
                    accountLinkingOptions.Value.AdminChannelId,
                    pending.AdminMessageId,
                    request.KnownAdminMessageId,
                    request.DiscordUserId,
                    logger,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var linked = await users
            .ReadForUpdateByDiscordUserIdAsync(request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);
        if (linked is not null)
        {
            linked.UnlinkDiscord(AccountUnlinkReason.LeftServer);
            LogLinkRemoved(request.DiscordUserId, linked.UserId, linked.Nickname);
        }

        return Result.Success();
    }

    [LoggerMessage(LogLevel.Warning,
        "Discord user {DiscordUserId} is no longer on the server, so their pending account linking request for " +
        "GeoGuessr user {GeoGuessrUserId} was canceled and deleted. They must start a new request if they rejoin.")]
    partial void LogPendingRequestCanceled(ulong discordUserId, string geoGuessrUserId);

    [LoggerMessage(LogLevel.Warning,
        "Discord user {DiscordUserId} is no longer on the server, so their link to GeoGuessr user {GeoGuessrUserId} " +
        "({Nickname}) was removed. They must link again if they rejoin.")]
    partial void LogLinkRemoved(ulong discordUserId, string geoGuessrUserId, string nickname);
}
