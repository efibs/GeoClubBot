using Configuration;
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
/// existing link is removed (which, through <c>AccountUnlinkedEvent</c>, deletes their private channel).
/// Sent when Discord reports the leave, and by <see cref="CompleteAccountLinkingHandler"/> when it finds
/// the member gone because that report was missed.
/// </summary>
public sealed record EndAccountLinkingForDepartedMemberCommand(ulong DiscordUserId) : ICommand<Result>;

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
            await DeleteAdminMessageAsync(pending.AdminMessageId, request.DiscordUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        var linked = await users
            .ReadForUpdateByDiscordUserIdAsync(request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);
        if (linked is not null)
        {
            linked.UnlinkDiscord();
            LogLinkRemoved(request.DiscordUserId, linked.UserId, linked.Nickname);
        }

        return Result.Success();
    }

    private async Task DeleteAdminMessageAsync(ulong? messageId, ulong discordUserId, CancellationToken cancellationToken)
    {
        if (messageId is null)
        {
            // Requests made before the message id was recorded keep their message; its buttons
            // now answer that there is no such request.
            LogAdminMessageUnknown(discordUserId);
            return;
        }

        try
        {
            await messages
                .DeleteMessageAsync(messageId.Value, accountLinkingOptions.Value.AdminChannelId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The request is gone either way; a message an admin already deleted must not undo that.
            LogAdminMessageDeleteFailed(ex, messageId.Value, discordUserId);
        }
    }

    [LoggerMessage(LogLevel.Warning,
        "Discord user {DiscordUserId} is no longer on the server, so their pending account linking request for " +
        "GeoGuessr user {GeoGuessrUserId} was canceled and deleted. They must start a new request if they rejoin.")]
    partial void LogPendingRequestCanceled(ulong discordUserId, string geoGuessrUserId);

    [LoggerMessage(LogLevel.Warning,
        "Discord user {DiscordUserId} is no longer on the server, so their link to GeoGuessr user {GeoGuessrUserId} " +
        "({Nickname}) was removed. They must link again if they rejoin.")]
    partial void LogLinkRemoved(ulong discordUserId, string geoGuessrUserId, string nickname);

    [LoggerMessage(LogLevel.Information,
        "The canceled linking request of Discord user {DiscordUserId} has no recorded admin message; it stays in the admin channel.")]
    partial void LogAdminMessageUnknown(ulong discordUserId);

    [LoggerMessage(LogLevel.Warning,
        "Could not delete admin message {MessageId} of the canceled linking request of Discord user {DiscordUserId}.")]
    partial void LogAdminMessageDeleteFailed(Exception ex, ulong messageId, ulong discordUserId);
}
