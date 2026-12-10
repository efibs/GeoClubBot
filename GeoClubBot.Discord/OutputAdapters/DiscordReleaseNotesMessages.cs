using System.Net;
using Configuration;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.InputAdapters.Interactions.ReleaseNotes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;

namespace GeoClubBot.Discord.OutputAdapters;

/// <summary>Posts the release notes' draft for admins and the notes for members (#573). Never throws.</summary>
public sealed partial class DiscordReleaseNotesMessages(
    DiscordSocketClient client,
    IBotManual manual,
    IOptions<ReleaseNotesConfiguration> configuration,
    IOptions<DiscordConfiguration> discordConfiguration,
    ILogger<DiscordReleaseNotesMessages> logger) : IReleaseNotesMessages
{
    public async Task<ulong?> PostDraftAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var settings = configuration.Value;
        try
        {
            if (settings.DraftChannelId is not { } channelId || await ChannelAsync(channelId).ConfigureAwait(false) is not { } channel)
            {
                LogNoChannel(logger, "draft", settings.DraftChannelId ?? 0);
                return null;
            }

            var (paths, ids) = await CommandsAsync().ConfigureAwait(false);
            var draft = ReleaseNotesFormatter.Draft(notes, settings, paths, ids);
            var message = await channel.SendMessageAsync(
                    draft.Content,
                    embed: draft.Embed,
                    components: draft.Components,
                    allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
            return message.Id;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, exception, "post the draft of", notes.ToVersion);
            return null;
        }
    }

    public async Task<DraftMessageUpdate> UpdateDraftAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var settings = configuration.Value;
        if (notes.DraftMessageId is not { } messageId || (notes.DraftChannelId ?? settings.DraftChannelId) is not { } channelId)
        {
            return DraftMessageUpdate.Missing;
        }

        try
        {
            if (await ChannelAsync(channelId).ConfigureAwait(false) is not { } channel
                || await channel.GetMessageAsync(messageId).ConfigureAwait(false) is not IUserMessage message)
            {
                return DraftMessageUpdate.Missing;
            }

            var (paths, ids) = await CommandsAsync().ConfigureAwait(false);
            var draft = ReleaseNotesFormatter.Draft(notes, settings, paths, ids);
            await message.ModifyAsync(properties =>
            {
                properties.Content = draft.Content;
                properties.Embeds = draft.Embed is null ? Array.Empty<Embed>() : new[] { draft.Embed };
                properties.Components = draft.Components;
                properties.AllowedMentions = AllowedMentions.None;
            }).ConfigureAwait(false);
            return DraftMessageUpdate.Updated;
        }
        catch (HttpException exception) when (exception.HttpCode == HttpStatusCode.NotFound)
        {
            return DraftMessageUpdate.Missing;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, exception, "update the draft of", notes.ToVersion);
            return DraftMessageUpdate.Failed;
        }
    }

    public async Task<ulong?> PublishAsync(ReleaseAnnouncement notes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var settings = configuration.Value;
        try
        {
            if (settings.ChannelId is not { } channelId || await ChannelAsync(channelId).ConfigureAwait(false) is not { } channel)
            {
                LogNoChannel(logger, "members'", settings.ChannelId ?? 0);
                return null;
            }

            var (paths, ids) = await CommandsAsync().ConfigureAwait(false);
            var embed = ReleaseNotesFormatter.Published(notes, settings, paths, ids);
            var message = await channel.SendMessageAsync(
                    settings.PingRoleId is { } roleId ? MentionUtils.MentionRole(roleId) : null,
                    embed: embed,
                    allowedMentions: settings.PingRoleId is { } pinged
                        ? new AllowedMentions { RoleIds = [pinged] }
                        : AllowedMentions.None)
                .ConfigureAwait(false);
            return message.Id;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, exception, "publish", notes.ToVersion);
            return null;
        }
    }

    private async Task<IMessageChannel?> ChannelAsync(ulong channelId) =>
        client.GetChannel(channelId) as IMessageChannel
        ?? await client.Rest.GetChannelAsync(channelId).ConfigureAwait(false) as IMessageChannel;

    /// <summary>The commands that may become mentions, and their ids in the server.</summary>
    private async Task<(IReadOnlyCollection<string> Paths, IReadOnlyDictionary<string, ulong> Ids)> CommandsAsync()
    {
        var paths = manual.AllFeatures()
            .SelectMany(feature => feature.Commands)
            .Where(command => command.Kind == ManualCommandKind.Slash)
            .Select(command => command.Name)
            .ToHashSet(StringComparer.Ordinal);

        IReadOnlyDictionary<string, ulong> ids = client.GetGuild(discordConfiguration.Value.ServerId) is { } guild
            ? await manual.CommandIdsAsync(guild).ConfigureAwait(false)
            : new Dictionary<string, ulong>();

        return (paths, ids);
    }

    [LoggerMessage(LogLevel.Warning, "Release notes: the {Kind} channel {ChannelId} is not one I can post in.")]
    static partial void LogNoChannel(ILogger logger, string kind, ulong channelId);

    [LoggerMessage(LogLevel.Warning, "Release notes: could not {Action} the notes for {Version}.")]
    static partial void LogFailed(ILogger logger, Exception exception, string action, string version);
}
