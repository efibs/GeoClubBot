using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.Strikes;

/// <summary>
/// Tells linked members that they got a strike (#635): in their private channel, else by direct message.
/// Call it only once the strike is saved. It never throws: the strike stands whether or not its member could
/// be told.
/// </summary>
public sealed partial class NewStrikeNotifier(
    IDiscordMessageAccess messages,
    IDiscordDirectMessageAccess directMessages,
    IClubMemberRepository clubMembers,
    ISender mediator,
    IOptions<ActivityCheckerConfiguration> activityCheckerConfig,
    TimeProvider timeProvider,
    ILogger<NewStrikeNotifier> logger)
{
    /// <summary>Tells every linked member who missed the check's requirements.</summary>
    /// <param name="checkedAt">When the check ran, which is the new strikes' date.</param>
    public async Task NotifyAfterCheckAsync(
        IEnumerable<ClubMemberActivityStatus> statuses, string clubName, int maxNumStrikes, DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        var expiresAt = checkedAt + activityCheckerConfig.Value.StrikeDecayTimeSpan;

        foreach (var status in statuses.Where(s => !s.TargetAchieved))
        {
            if (status.DiscordUserId is not { } discordUserId)
            {
                continue;
            }

            try
            {
                var message = StrikeTexts.MissedWeeklyCheck(
                    clubName, [.. status.RequirementResults.Where(r => !r.Met)], status.IndividualTargetReason,
                    status.NumStrikes, maxNumStrikes, expiresAt);
                var member = await clubMembers
                    .ReadClubMemberByUserIdAsync(status.UserId, cancellationToken)
                    .ConfigureAwait(false);
                await SendAsync(discordUserId, PrivateChannelOf(member), message, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogNotifyingFailed(logger, ex, status.UserId);
            }
        }
    }

    /// <summary>Tells the member, if linked, that an admin gave them this strike. One that already expired is not mentioned.</summary>
    public async Task NotifyAddedByAdminAsync(ClubMemberStrike strike, CancellationToken cancellationToken)
    {
        try
        {
            var decay = activityCheckerConfig.Value.StrikeDecayTimeSpan;
            if (strike.IsExpired(timeProvider.GetUtcNow(), decay))
            {
                return;
            }

            var member = await clubMembers
                .ReadClubMemberByUserIdAsync(strike.UserId, cancellationToken)
                .ConfigureAwait(false);
            if (member?.User.DiscordUserId is not { } discordUserId)
            {
                return;
            }

            var current = await mediator
                .Send(new GetMemberStrikesAndExcusesQuery(strike.UserId), cancellationToken)
                .ConfigureAwait(false);

            var message = StrikeTexts.AddedByAdmin(
                strike.Timestamp, current.ActiveStrikes.Count, current.MaxNumStrikes, strike.Timestamp + decay);
            await SendAsync(discordUserId, PrivateChannelOf(member), message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogNotifyingFailed(logger, ex, strike.UserId);
        }
    }

    // The channel of someone who left every club is archived, where they would hardly look.
    private static ulong? PrivateChannelOf(ClubMember? member) =>
        member?.ClubId is null ? null : member.PrivateTextChannelId;

    private async Task SendAsync(
        ulong discordUserId, ulong? privateChannelId, string message, CancellationToken cancellationToken)
    {
        if (privateChannelId is { } channelId)
        {
            try
            {
                // Mentioned, because a message in a channel notifies nobody by itself.
                await messages
                    .SendMessageAsync(
                        $"<@{discordUserId}>\n{message}", channelId, new MessageMentions([], [discordUserId], Everyone: false),
                        cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPrivateChannelFailed(logger, ex, channelId, discordUserId);
            }
        }

        var sent = await directMessages
            .SendDirectMessageAsync(discordUserId, message, cancellationToken)
            .ConfigureAwait(false);
        if (sent.IsFailure)
        {
            LogNotDelivered(logger, discordUserId, sent.Error.Code);
        }
    }

    // Closed DMs are the member's choice and the adapter has already logged why, so this is no warning.
    [LoggerMessage(LogLevel.Information, "Discord user {DiscordUserId} could not be told about their new strike ({ErrorCode}).")]
    static partial void LogNotDelivered(ILogger<NewStrikeNotifier> logger, ulong discordUserId, string errorCode);

    [LoggerMessage(LogLevel.Warning, "Posting a new strike in the private channel {ChannelId} of Discord user {DiscordUserId} failed; sending a direct message instead.")]
    static partial void LogPrivateChannelFailed(ILogger<NewStrikeNotifier> logger, Exception ex, ulong channelId, ulong discordUserId);

    [LoggerMessage(LogLevel.Error, "Telling member {UserId} about their new strike failed.")]
    static partial void LogNotifyingFailed(ILogger<NewStrikeNotifier> logger, Exception ex, string userId);
}
