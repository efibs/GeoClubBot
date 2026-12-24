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
/// Catches up on server leaves the bot missed while it was offline (#543): every Discord user with a link
/// or a pending linking request is checked against the server, and for each one who is gone
/// <see cref="EndAccountLinkingForDepartedMemberCommand"/> is sent, exactly as if Discord had reported the
/// leave. Runs after the start-up sync and as <c>/gg-account-link-admin unlink-departed</c>.
/// </summary>
/// <param name="DryRun">Only report who would be unlinked; change nothing.</param>
/// <param name="IgnoreLimit">
/// Go ahead even when more members look gone than
/// <see cref="GeoGuessrAccountLinkingConfiguration.MaxDepartedMembersPerSweep"/> allows.
/// </param>
public sealed record UnlinkDepartedMembersCommand(bool DryRun, bool IgnoreLimit = false)
    : ICommand<Result<DepartedMembersSweepReport>>;

/// <summary>A Discord user who is no longer on the server, with what account linking held for them.</summary>
/// <param name="LinkedGeoGuessrUserId">Their linked GeoGuessr account, if they had one.</param>
/// <param name="LinkedNickname">That account's nickname.</param>
/// <param name="PendingGeoGuessrUserId">The GeoGuessr account of their pending linking request, if any.</param>
public sealed record DepartedMember(
    ulong DiscordUserId,
    string? LinkedGeoGuessrUserId,
    string? LinkedNickname,
    string? PendingGeoGuessrUserId);

/// <param name="CheckedCount">How many Discord users were checked against the server.</param>
/// <param name="Departed">Everyone found gone; unless stopped or a dry run, their links and requests were ended.</param>
/// <param name="Unverifiable">Users Discord could not be asked about; left alone until the next sweep.</param>
/// <param name="Failed">Departed users whose link or request could not be ended.</param>
/// <param name="StoppedByLimit">More than <paramref name="Limit"/> looked gone, so nothing was changed.</param>
public sealed record DepartedMembersSweepReport(
    bool DryRun,
    int CheckedCount,
    IReadOnlyList<DepartedMember> Departed,
    IReadOnlyList<ulong> Unverifiable,
    IReadOnlyList<ulong> Failed,
    bool StoppedByLimit,
    int Limit)
{
    /// <summary>Whether the departed members' links and requests were (or are being) ended.</summary>
    public bool Applied => !DryRun && !StoppedByLimit;
}

public sealed partial class UnlinkDepartedMembersHandler(
    IGeoGuessrUserRepository users,
    IAccountLinkingRequestRepository requests,
    IDiscordGuildMembershipAccess guildMembership,
    ISender mediator,
    IOptions<GeoGuessrAccountLinkingConfiguration> options,
    ILogger<UnlinkDepartedMembersHandler> logger)
    : IRequestHandler<UnlinkDepartedMembersCommand, Result<DepartedMembersSweepReport>>
{
    public async Task<Result<DepartedMembersSweepReport>> Handle(UnlinkDepartedMembersCommand request,
        CancellationToken cancellationToken)
    {
        var limit = options.Value.MaxDepartedMembersPerSweep;

        var linked = (await users.ReadAllLinkedUsersAsync(cancellationToken).ConfigureAwait(false))
            .Where(u => u.DiscordUserId.HasValue)
            .GroupBy(u => u.DiscordUserId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
        var pending = (await requests.ReadAllRequestsAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(r => r.DiscordUserId)
            .ToDictionary(g => g.Key, g => g.First());

        var discordUserIds = linked.Keys.Union(pending.Keys).Order().ToList();
        var departed = new List<DepartedMember>();
        var unverifiable = new List<ulong>();

        foreach (var discordUserId in discordUserIds)
        {
            var isMember = false;
            try
            {
                isMember = await guildMembership.IsMemberAsync(discordUserId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Unknown is never "left": the member stays linked until a sweep can ask Discord.
                LogMembershipUnverifiable(ex, discordUserId);
                unverifiable.Add(discordUserId);
                continue;
            }

            if (!isMember)
            {
                var user = linked.GetValueOrDefault(discordUserId);
                departed.Add(new DepartedMember(
                    discordUserId,
                    user?.UserId,
                    user?.Nickname,
                    pending.GetValueOrDefault(discordUserId)?.GeoGuessrUserId));
            }
        }

        var stoppedByLimit = departed.Count > limit && !request.IgnoreLimit;
        var failed = new List<ulong>();

        if (stoppedByLimit)
        {
            LogStoppedByLimit(departed.Count, discordUserIds.Count, limit);
        }
        else if (request.DryRun)
        {
            foreach (var member in departed)
            {
                LogWouldEnd(member.DiscordUserId, member.LinkedNickname, member.PendingGeoGuessrUserId);
            }
        }
        else
        {
            foreach (var member in departed)
            {
                if (!await EndAsync(member.DiscordUserId, cancellationToken).ConfigureAwait(false))
                {
                    failed.Add(member.DiscordUserId);
                }
            }
        }

        LogSweepFinished(request.DryRun, discordUserIds.Count, departed.Count, unverifiable.Count, failed.Count, stoppedByLimit);

        return new DepartedMembersSweepReport(
            request.DryRun, discordUserIds.Count, departed, unverifiable, failed, stoppedByLimit, limit);
    }

    /// <summary>Each member in a command of its own, so one failure leaves the others' changes saved.</summary>
    private async Task<bool> EndAsync(ulong discordUserId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await mediator
                .Send(new EndAccountLinkingForDepartedMemberCommand(discordUserId), cancellationToken)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                LogEndRejected(discordUserId, result.Error.Message);
            }

            return result.IsSuccess;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEndFailed(ex, discordUserId);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Warning,
        "Could not check whether Discord user {DiscordUserId} is still on the server; their account link is " +
        "left alone until the next sweep.")]
    partial void LogMembershipUnverifiable(Exception ex, ulong discordUserId);

    [LoggerMessage(LogLevel.Error,
        "{DepartedCount} of {CheckedCount} linked or linking Discord users look gone from the server, more than " +
        "the {Limit} allowed, so nobody was unlinked. Check the server id and Discord's status, then run " +
        "/gg-account-link-admin unlink-departed (ignore-limit to go ahead anyway).")]
    partial void LogStoppedByLimit(int departedCount, int checkedCount, int limit);

    [LoggerMessage(LogLevel.Information,
        "Dry run: Discord user {DiscordUserId} is no longer on the server; their link ({Nickname}) and pending " +
        "request (GeoGuessr user {PendingGeoGuessrUserId}) would be ended.")]
    partial void LogWouldEnd(ulong discordUserId, string? nickname, string? pendingGeoGuessrUserId);

    [LoggerMessage(LogLevel.Warning,
        "Ending account linking for departed Discord user {DiscordUserId} was rejected: {Error}")]
    partial void LogEndRejected(ulong discordUserId, string error);

    [LoggerMessage(LogLevel.Error, "Ending account linking for departed Discord user {DiscordUserId} failed.")]
    partial void LogEndFailed(Exception ex, ulong discordUserId);

    [LoggerMessage(LogLevel.Information,
        "Departed members sweep (dry run: {DryRun}): checked {CheckedCount} Discord users, {DepartedCount} gone, " +
        "{UnverifiableCount} could not be checked, {FailedCount} failed, stopped by the limit: {StoppedByLimit}.")]
    partial void LogSweepFinished(bool dryRun, int checkedCount, int departedCount, int unverifiableCount,
        int failedCount, bool stoppedByLimit);
}
