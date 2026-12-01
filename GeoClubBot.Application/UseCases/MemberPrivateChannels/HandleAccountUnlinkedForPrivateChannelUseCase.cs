using Entities.Events;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.MemberPrivateChannels;

/// <summary>
/// Archives the private channel of a member whose account link ended (#544), whether an admin removed it or
/// the member left the server, so its history survives until a re-link restores it or the archive time runs out.
/// </summary>
public partial class HandleAccountUnlinkedForPrivateChannelUseCase(
    ISender mediator,
    IClubMemberRepository clubMembers,
    ILogger<HandleAccountUnlinkedForPrivateChannelUseCase> logger)
    : INotificationHandler<AccountUnlinkedEvent>
{
    public async Task Handle(AccountUnlinkedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            var clubMember = await clubMembers
                .ReadClubMemberByUserIdAsync(notification.UserId, cancellationToken)
                .ConfigureAwait(false);

            if (clubMember?.PrivateTextChannelId is null)
            {
                return;
            }

            LogArchivingPrivateChannel(logger, notification.Nickname, notification.Reason);

            var reason = notification.Reason switch
            {
                AccountUnlinkReason.LeftServer => PrivateChannelArchiveReason.LeftServer,
                _ => PrivateChannelArchiveReason.Unlinked
            };

            var result = await mediator
                .Send(new ArchiveMemberPrivateChannelCommand(clubMember, reason), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                LogFailedToArchivePrivateChannel(logger, notification.Nickname, result.Error.Message);
            }
        }
        catch (Exception e)
        {
            LogUnhandled(logger, e);
        }
    }

    [LoggerMessage(LogLevel.Information,
        "Account of club member '{clubMemberNickname}' was unlinked ({Reason}); archiving their private text channel...")]
    static partial void LogArchivingPrivateChannel(ILogger<HandleAccountUnlinkedForPrivateChannelUseCase> logger,
        string clubMemberNickname, AccountUnlinkReason reason);

    [LoggerMessage(LogLevel.Warning, "Failed to archive the private channel of unlinked member '{clubMemberNickname}': {Error}")]
    static partial void LogFailedToArchivePrivateChannel(ILogger<HandleAccountUnlinkedForPrivateChannelUseCase> logger,
        string clubMemberNickname, string error);

    [LoggerMessage(LogLevel.Error, "Error while handling HandleAccountUnlinkedForPrivateChannelUseCase")]
    static partial void LogUnhandled(ILogger<HandleAccountUnlinkedForPrivateChannelUseCase> logger, Exception ex);
}
