using System.Text;
using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.UseCases.Users;

namespace UseCases.UseCases.ClubMemberActivity;

public sealed record ClubMemberActivityRewardCommand(List<ClubMemberActivityStatus> Statuses) : ICommand;

public sealed partial class ClubMemberActivityRewardHandler(
    ISender mediator,
    IDiscordServerRolesAccess discordServerRolesAccess,
    IDiscordMessageAccess discordMessageAccess,
    ILogger<ClubMemberActivityRewardHandler> logger,
    IOptions<ActivityRewardConfiguration> config) : IRequestHandler<ClubMemberActivityRewardCommand, Unit>
{
    public async Task<Unit> Handle(ClubMemberActivityRewardCommand request, CancellationToken cancellationToken)
    {
        LogStartingRewardMemberActivity(logger);

        // Rule XP by default: the 100 XP board-clear bonus goes to whoever happens to finish a
        // board's last mission, which would otherwise decide the MVPs more than activity does.
        Func<ClubMemberActivityStatus, int> xpOf = config.Value.UseRuleXp
            ? s => s.RankingXp
            : s => s.XpSinceLastUpdate;

        var leaderboard = request.Statuses
            .Where(s => xpOf(s) > 0)
            .GroupBy(xpOf)
            .OrderByDescending(g => g.Key)
            .Take(3)
            .ToList();

        var mvpPlayerUserIds = await MentionMvpsAsync(leaderboard, cancellationToken).ConfigureAwait(false);

        await UpdateRolesAsync(mvpPlayerUserIds, cancellationToken).ConfigureAwait(false);

        return Unit.Value;
    }

    private async Task<List<string>> MentionMvpsAsync(List<IGrouping<int, ClubMemberActivityStatus>> leaderboard, CancellationToken cancellationToken)
    {
        IEnumerable<string> mvpPlayerUserIds = [];

        try
        {
            if (leaderboard.Count == 0)
            {
                return [];
            }

            var msgBuilder = new StringBuilder("# The new MVP's of the club are here! :partying_face:\n");
            msgBuilder.AppendLine($"The club members that earned the most {(config.Value.UseRuleXp ? "rule XP" : "XP")} since the last weekly check are:");

            var place = 1;
            foreach (var group in leaderboard)
            {
                msgBuilder.Append("**#");
                msgBuilder.Append(place);
                msgBuilder.Append(":** With ");
                msgBuilder.Append(group.Key);
                msgBuilder.Append("XP: ");
                msgBuilder.Append(string.Join(", ", group.Select(s => s.Nickname)));

                if (place == 1)
                {
                    msgBuilder.Append(group.Count() > 1
                        ? " (Our new MVP's) :clap: "
                        : " (Our new MVP) :clap: ");

                    mvpPlayerUserIds = group.Select(s => s.UserId);
                }

                msgBuilder.AppendLine();
                place++;
            }

            await discordMessageAccess
                .SendMessageAsync(msgBuilder.ToString(), config.Value.TextChannelId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogFailedToMentionMvps(logger, ex);
        }

        return mvpPlayerUserIds.ToList();
    }

    private async Task UpdateRolesAsync(IEnumerable<string> mvpPlayerUserIds, CancellationToken cancellationToken)
    {
        var discordUserIds = await mediator
            .Send(new GeoGuessrUserIdsToDiscordUserIdsQuery(mvpPlayerUserIds), cancellationToken)
            .ConfigureAwait(false);

        var membersWithMvpRole = await discordServerRolesAccess
            .ReadMembersWithRoleAsync(config.Value.MvpRoleId, cancellationToken)
            .ConfigureAwait(false);

        var membersToAddMvpRole = discordUserIds.Except(membersWithMvpRole);
        var membersToRemoveMvpRole = membersWithMvpRole.Except(discordUserIds);

        await discordServerRolesAccess
            .AddRoleToMembersByUserIdsAsync(membersToAddMvpRole, config.Value.MvpRoleId, cancellationToken)
            .ConfigureAwait(false);
        await discordServerRolesAccess
            .RemoveRoleFromPlayersAsync(membersToRemoveMvpRole, config.Value.MvpRoleId, cancellationToken)
            .ConfigureAwait(false);
    }

    [LoggerMessage(LogLevel.Debug, "Starting reward member activity")]
    static partial void LogStartingRewardMemberActivity(ILogger<ClubMemberActivityRewardHandler> logger);

    [LoggerMessage(LogLevel.Error, "Failed to mention MVPs.")]
    static partial void LogFailedToMentionMvps(ILogger<ClubMemberActivityRewardHandler> logger, Exception ex);
}
