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
/// Ends one pending linking request that was not completed within
/// <see cref="GeoGuessrAccountLinkingConfiguration.RequestLifetimeDays"/> (#546): the request and its admin
/// message are deleted, the member is told by DM and the admins by a short notice in their channel.
/// Sent by <see cref="ExpireStaleAccountLinkingRequestsCommand"/>, one request per command.
/// </summary>
public sealed record ExpireAccountLinkingRequestCommand(ulong DiscordUserId, string GeoGuessrUserId)
    : ICommand<Result<MemberDmOutcome>>;

public sealed partial class ExpireAccountLinkingRequestHandler(
    IAccountLinkingRequestRepository requests,
    IDiscordMessageAccess messages,
    IDiscordDirectMessageAccess directMessages,
    TimeProvider timeProvider,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingOptions,
    ILogger<ExpireAccountLinkingRequestHandler> logger)
    : IRequestHandler<ExpireAccountLinkingRequestCommand, Result<MemberDmOutcome>>
{
    public static string ExpiredMessage(int lifetimeDays) =>
        "Your GeoGuessr account linking request expired because it wasn't completed within " +
        $"{DaysText(lifetimeDays)}. You can start a new one with `/gg-account link`.";

    public static string AdminNotice(ulong discordUserId, string geoGuessrUserId, int lifetimeDays,
        MemberDmOutcome memberTold) =>
        $"The linking request of <@{discordUserId}> (id: {discordUserId}) for GeoGuessr account " +
        $"[{geoGuessrUserId}](<https://www.geoguessr.com/user/{geoGuessrUserId}>) expired because it wasn't " +
        $"completed within {DaysText(lifetimeDays)}. {MemberToldNote(memberTold)}";

    public async Task<Result<MemberDmOutcome>> Handle(ExpireAccountLinkingRequestCommand request,
        CancellationToken cancellationToken)
    {
        var options = accountLinkingOptions.Value;

        var linkingRequest = await requests
            .ReadRequestAsync(request.DiscordUserId, request.GeoGuessrUserId, cancellationToken)
            .ConfigureAwait(false);

        // Completed or canceled since the sweep read it.
        if (linkingRequest is null)
        {
            return Error.NotFound(
                "account_linking.request_not_found",
                "There was no account-linking request for the given accounts.");
        }

        if (!linkingRequest.HasExpired(timeProvider.GetUtcNow(), options.RequestLifetime))
        {
            return Error.Conflict(
                "account_linking.request_not_expired",
                "The account-linking request has not expired yet.");
        }

        requests.DeleteRequest(linkingRequest);
        LogRequestExpired(request.DiscordUserId, request.GeoGuessrUserId, linkingRequest.CreatedAt,
            options.RequestLifetimeDays);

        await AccountLinkingAdminMessage
            .DeleteAsync(
                messages,
                options.AdminChannelId,
                linkingRequest.AdminMessageId,
                knownMessageId: null,
                request.DiscordUserId,
                logger,
                cancellationToken)
            .ConfigureAwait(false);

        var memberTold = await TellMemberAsync(request.DiscordUserId, options.RequestLifetimeDays, cancellationToken)
            .ConfigureAwait(false);

        await TellAdminsAsync(request, options, memberTold, cancellationToken).ConfigureAwait(false);

        return memberTold;
    }

    private async Task<MemberDmOutcome> TellMemberAsync(ulong discordUserId, int lifetimeDays,
        CancellationToken cancellationToken)
    {
        var sent = await directMessages
            .SendDirectMessageAsync(discordUserId, ExpiredMessage(lifetimeDays), cancellationToken)
            .ConfigureAwait(false);
        if (sent.IsFailure)
        {
            // The request is gone either way; the member only misses being told.
            LogExpiryDmFailed(discordUserId, sent.Error.Code, sent.Error.Message);
        }

        return MemberDm.OutcomeOf(sent);
    }

    private async Task TellAdminsAsync(ExpireAccountLinkingRequestCommand request,
        GeoGuessrAccountLinkingConfiguration options, MemberDmOutcome memberTold, CancellationToken cancellationToken)
    {
        try
        {
            // The member is shown by mention but never pinged.
            await messages
                .SendMessageAsync(
                    AdminNotice(request.DiscordUserId, request.GeoGuessrUserId, options.RequestLifetimeDays, memberTold),
                    options.AdminChannelId,
                    MessageMentions.None,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAdminNoticeFailed(ex, request.DiscordUserId);
        }
    }

    private static string DaysText(int days) => days == 1 ? "1 day" : $"{days} days";

    private static string MemberToldNote(MemberDmOutcome memberTold) => memberTold switch
    {
        MemberDmOutcome.Delivered => "They were told by DM.",
        MemberDmOutcome.DmsClosed => "I couldn't DM them because they don't accept direct messages from the bot.",
        MemberDmOutcome.LeftServer => "I couldn't DM them because they're no longer on the server.",
        MemberDmOutcome.Failed => "Sending them a DM failed (see the logs).",
        _ => string.Empty,
    };

    [LoggerMessage(LogLevel.Information,
        "The account linking request of Discord user {DiscordUserId} for GeoGuessr user {GeoGuessrUserId}, started " +
        "{CreatedAt}, expired after {LifetimeDays} days.")]
    partial void LogRequestExpired(ulong discordUserId, string geoGuessrUserId, DateTimeOffset createdAt, int lifetimeDays);

    [LoggerMessage(LogLevel.Warning,
        "Could not tell Discord user {DiscordUserId} by DM that their account linking request expired ({ErrorCode}: {ErrorDescription}).")]
    partial void LogExpiryDmFailed(ulong discordUserId, string errorCode, string errorDescription);

    [LoggerMessage(LogLevel.Warning,
        "Could not tell the admins that the account linking request of Discord user {DiscordUserId} expired.")]
    partial void LogAdminNoticeFailed(Exception ex, ulong discordUserId);
}
