using Configuration;
using Discord.WebSocket;
using Entities;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Notifications;

namespace GeoClubBot.Discord.OutputAdapters;

public sealed class DiscordActivityStatusMessageSender(
    DiscordSocketClient client,
    IActivityStatusMessageFormatter formatter,
    IOptions<DiscordConfiguration> discordConfig,
    IOptions<ActivityCheckerConfiguration> activityCheckerConfig) : IActivityStatusMessageSender
{
    public Task SendActivityStatusUpdateMessageAsync(
        List<ClubMemberActivityStatus> statuses, string clubName, string requirements, int maxNumStrikes, CancellationToken cancellationToken = default) =>
        SendAsync(formatter.FormatStatusUpdate(statuses, clubName, requirements, maxNumStrikes));

    public Task SendAverageXpMessageAsync(
        List<ClubMemberAverageXp> topMembers,
        List<ClubMemberAverageXp> bottomMembers,
        string clubName,
        int historyDepth,
        CancellationToken cancellationToken = default) =>
        SendAsync(formatter.FormatAverageXpSummary(topMembers, bottomMembers, historyDepth));

    public Task SendMissionCompletionMessageAsync(
        List<ClubMemberMissionCompletion> slowestMembers,
        List<ClubMemberMissionCompletion> unfinishedMembers,
        TimeSpan averageWindow,
        CancellationToken cancellationToken = default) =>
        SendAsync(formatter.FormatMissionCompletionSummary(slowestMembers, unfinishedMembers, averageWindow));

    private async Task SendAsync(IReadOnlyList<ActivityReportMessage> messages)
    {
        if (messages.Count == 0)
        {
            return;
        }

        var channel = ResolveChannel();
        foreach (var message in messages)
        {
            var mentions = DiscordDiscordMessageAccess.ToAllowedMentions(new MessageMentions([], message.MentionedUserIds, Everyone: false));
            await channel.SendMessageAsync(message.Text, allowedMentions: mentions).ConfigureAwait(false);
        }
    }

    private SocketTextChannel ResolveChannel()
    {
        var server = client.GetGuild(discordConfig.Value.ServerId)
            ?? throw new InvalidOperationException($"No server found for id {discordConfig.Value.ServerId}");

        return server.GetTextChannel(activityCheckerConfig.Value.TextChannelId)
            ?? throw new InvalidOperationException($"No channel found for id {activityCheckerConfig.Value.TextChannelId}");
    }
}
