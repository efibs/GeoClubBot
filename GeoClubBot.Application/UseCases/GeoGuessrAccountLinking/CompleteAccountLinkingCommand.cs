using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.Users;
using Utilities;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <param name="KnownAdminMessageId">
/// The admin-channel message the caller knows (the one whose button was pressed), deleted when the request
/// has no recorded message id (requests made before #539).
/// </param>
public sealed record CompleteAccountLinkingCommand(
    ulong DiscordUserId,
    string GeoGuessrUserId,
    string OneTimePassword,
    ulong? KnownAdminMessageId = null)
    : ICommand<Result<AccountLinkingCompleted>>;

/// <param name="User">The GeoGuessr account now linked.</param>
/// <param name="MemberTold">Whether the member was told by DM (#545).</param>
public sealed record AccountLinkingCompleted(GeoGuessrUser User, MemberDmOutcome MemberTold);

public sealed partial class CompleteAccountLinkingHandler(
    IAccountLinkingRequestRepository requests,
    IGeoGuessrUserRepository users,
    ISender mediator,
    IDiscordServerRolesAccess rolesAccess,
    IDiscordGuildMembershipAccess guildMembership,
    IDiscordMessageAccess messages,
    IDiscordDirectMessageAccess directMessages,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingOptions,
    ILogger<CompleteAccountLinkingHandler> logger)
    : IRequestHandler<CompleteAccountLinkingCommand, Result<AccountLinkingCompleted>>
{
    private readonly ulong _hasLinkedRoleId = accountLinkingOptions.Value.HasLinkedRoleId;
    private readonly ulong _adminChannelId = accountLinkingOptions.Value.AdminChannelId;

    internal static string LinkedMessage(string nickname) =>
        $"Your GeoGuessr account \"{nickname}\" was successfully linked to this Discord account.\n\n" +
        "Type `/help` in the server to see everything you can do now.";

    public async Task<Result<AccountLinkingCompleted>> Handle(CompleteAccountLinkingCommand request, CancellationToken cancellationToken)
    {
        var linkingRequest = await requests
            .ReadRequestAsync(request.DiscordUserId, request.GeoGuessrUserId, cancellationToken)
            .ConfigureAwait(false);

        if (linkingRequest is null)
        {
            return Error.NotFound(
                "account_linking.request_not_found",
                $"There is no linking request for Discord user with id {request.DiscordUserId} and GeoGuessr user with id {request.GeoGuessrUserId}.");
        }

        // A member who left must never end up linked (#539). Checked before the password, so the
        // request ends whatever was typed; normally the leave already ended it, but that event can be
        // missed while the bot is offline.
        var isMember = await guildMembership
            .IsMemberAsync(request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);
        if (!isMember)
        {
            LogRejectedMemberLeft(logger, request.DiscordUserId, request.GeoGuessrUserId);
            await mediator
                .Send(new EndAccountLinkingForDepartedMemberCommand(request.DiscordUserId, request.KnownAdminMessageId), cancellationToken)
                .ConfigureAwait(false);

            return Error.Conflict(
                "account_linking.member_left",
                $"Account linking rejected: <@{request.DiscordUserId}> is no longer on this server. " +
                "Their linking request was canceled and deleted; they have to start a new one if they rejoin.");
        }

        if (!linkingRequest.Matches(request.OneTimePassword))
        {
            return Error.Validation(
                "account_linking.otp_mismatch",
                "Account linking failed: Wrong password. Please try again.");
        }

        // Ensure the user exists locally (sync from API on first contact)
        var ensured = await mediator
            .Send(new ReadOrSyncGeoGuessrUserByUserIdQuery(request.GeoGuessrUserId), cancellationToken)
            .ConfigureAwait(false);
        if (ensured.IsFailure)
        {
            return Error.Unexpected(
                "account_linking.user_sync_failed",
                $"User with id {request.GeoGuessrUserId} could not be synced from the GeoGuessr API.");
        }

        var trackedUser = await users
            .ReadForUpdateByUserIdAsync(request.GeoGuessrUserId, cancellationToken)
            .ConfigureAwait(false);
        if (trackedUser is null)
        {
            return Error.NotFound(
                "account_linking.user_not_found",
                $"GeoGuessr user with id {request.GeoGuessrUserId} was not found after syncing.");
        }

        trackedUser.LinkDiscord(request.DiscordUserId);
        requests.DeleteRequest(linkingRequest);

        // Save so the linked Discord ID is visible to the role-assignment call below.
        // The UnitOfWorkBehavior would otherwise only save on return.
        // We call the role assignment outside the unit of work because it's an external side effect
        // — the persisted change must be in place first.
        await rolesAccess
            .AddRoleToMembersByUserIdsAsync([request.DiscordUserId], _hasLinkedRoleId, cancellationToken)
            .ConfigureAwait(false);

        await AccountLinkingAdminMessage
            .DeleteAsync(
                messages,
                _adminChannelId,
                linkingRequest.AdminMessageId,
                request.KnownAdminMessageId,
                request.DiscordUserId,
                logger,
                cancellationToken)
            .ConfigureAwait(false);

        LogAccountLinked(logger, request.DiscordUserId, request.GeoGuessrUserId);

        var memberTold = await TellMemberAsync(request.DiscordUserId, trackedUser.Nickname, cancellationToken)
            .ConfigureAwait(false);
        return new AccountLinkingCompleted(trackedUser, memberTold);
    }

    private async Task<MemberDmOutcome> TellMemberAsync(ulong discordUserId, string nickname,
        CancellationToken cancellationToken)
    {
        var sent = await directMessages
            .SendDirectMessageAsync(discordUserId, LinkedMessage(nickname), cancellationToken)
            .ConfigureAwait(false);
        if (sent.IsFailure)
        {
            // The link stands; the member only misses being told.
            LogLinkedDmFailed(logger, discordUserId, nickname, sent.Error.Code, sent.Error.Message);
        }

        return MemberDm.OutcomeOf(sent);
    }

    [LoggerMessage(LogLevel.Warning,
        "Rejected completing the account linking of Discord user {DiscordUserId} to GeoGuessr user {GeoGuessrUserId}: " +
        "the Discord user is no longer on the server. The request is being canceled.")]
    static partial void LogRejectedMemberLeft(ILogger<CompleteAccountLinkingHandler> logger, ulong discordUserId, string geoGuessrUserId);

    [LoggerMessage(LogLevel.Warning,
        "Could not tell Discord user {DiscordUserId} by DM that their GeoGuessr account {Nickname} was linked " +
        "({ErrorCode}: {ErrorDescription}).")]
    static partial void LogLinkedDmFailed(ILogger<CompleteAccountLinkingHandler> logger, ulong discordUserId,
        string nickname, string errorCode, string errorDescription);

    [LoggerMessage(LogLevel.Information, "Discord user {DiscordUserId} linked to GeoGuessr user {GeoGuessrUserId}.")]
    static partial void LogAccountLinked(ILogger<CompleteAccountLinkingHandler> logger, ulong discordUserId, string geoGuessrUserId);
}
