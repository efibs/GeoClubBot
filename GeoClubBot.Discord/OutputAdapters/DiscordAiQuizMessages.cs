using Discord;
using Discord.WebSocket;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.AI;
using Microsoft.Extensions.Logging;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;

namespace GeoClubBot.Discord.OutputAdapters;

/// <summary>
/// The quiz's messages the bot sends on its own: a question's answer once its time is up (#491), a
/// report to the admins (#582), and a series' questions and scoreboard (#576).
/// </summary>
public sealed partial class DiscordAiQuizMessages(DiscordSocketClient client, IImageRelay imageRelay, ILogger<DiscordAiQuizMessages> logger)
    : IAiQuizMessages
{
    public async Task<ulong?> PostRoundAsync(AiQuizRound round, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(round);

        try
        {
            if (await ReadChannelAsync(round.ChannelId).ConfigureAwait(false) is not { } channel)
            {
                return null;
            }

            var text = AiQuizFormatter.Question(round);
            var buttons = AiQuizFormatter.Buttons(round);

            // Uploaded from the relay when the picture is a relayed one, so it shows whether or not Discord
            // can reach this host; linked otherwise. As a single question is posted.
            if (RelayedImageUrl.TryReadName(round.ImageUrl, out var storedName)
                && await imageRelay.ReadAsync(storedName, cancellationToken).ConfigureAwait(false) is { } stored)
            {
                await using (stored.Content.ConfigureAwait(false))
                {
                    var extension = RelayedImageUrl.TrySplitName(storedName, out _, out var ext) && !string.IsNullOrEmpty(ext) ? ext : ".jpg";
                    var uploaded = await channel.SendFileAsync(stored.Content, $"quiz{extension}", text, components: buttons,
                            allowedMentions: AllowedMentions.None)
                        .ConfigureAwait(false);
                    return uploaded.Id;
                }
            }

            var posted = await channel.SendMessageAsync(text, embed: new EmbedBuilder().WithImageUrl(round.ImageUrl).Build(), components: buttons,
                    allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
            return posted.Id;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogPostFailed(logger, exception, round.Id);
            return null;
        }
    }

    public async Task<bool> PostSeriesEndAsync(QuizSeriesScoreboard scoreboard, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scoreboard);

        try
        {
            if (await ReadChannelAsync(scoreboard.Series.ChannelId).ConfigureAwait(false) is not { } channel)
            {
                return false;
            }

            await channel.SendMessageAsync(AiQuizFormatter.SeriesEnd(scoreboard), allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogSeriesEndFailed(logger, exception, scoreboard.Series.Id);
            return false;
        }
    }

    private async Task<IMessageChannel?> ReadChannelAsync(ulong channelId) =>
        client.GetChannel(channelId) as IMessageChannel
        ?? await client.Rest.GetChannelAsync(channelId).ConfigureAwait(false) as IMessageChannel;

    public async Task<bool> ShowAnswerAsync(AiQuizRound round, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(round);

        if (round.MessageId is not { } messageId)
        {
            return false;
        }

        try
        {
            var channel = client.GetChannel(round.ChannelId) as IMessageChannel
                          ?? await client.Rest.GetChannelAsync(round.ChannelId).ConfigureAwait(false) as IMessageChannel;
            if (channel is null || await channel.GetMessageAsync(messageId).ConfigureAwait(false) is not IUserMessage message)
            {
                return false;
            }

            await message.ModifyAsync(properties =>
            {
                properties.Content = AiQuizFormatter.Revealed(round);
                properties.Components = AiQuizFormatter.Buttons(round);
                properties.AllowedMentions = AllowedMentions.None;
            }).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, exception, round.Id);
            return false;
        }
    }

    public async Task<bool> PostReportAsync(QuizReportNotice notice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notice);

        try
        {
            var channel = client.GetChannel(notice.ChannelId) as IMessageChannel
                          ?? await client.Rest.GetChannelAsync(notice.ChannelId).ConfigureAwait(false) as IMessageChannel;
            if (channel is null)
            {
                return false;
            }

            await channel.SendMessageAsync(
                    AiQuizFormatter.ReportNotice(notice),
                    embed: new EmbedBuilder().WithImageUrl(notice.Round.ImageUrl).Build(),
                    components: AiQuizFormatter.RetireButtons(notice.Round.ChunkId, notice.Round.Kind, notice.Retired),
                    allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogReportFailed(logger, exception, notice.Round.Id);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Could not post quiz round {RoundId} of a series.")]
    static partial void LogPostFailed(ILogger logger, Exception exception, Guid roundId);

    [LoggerMessage(LogLevel.Warning, "Could not post the scoreboard of quiz series {SeriesId}.")]
    static partial void LogSeriesEndFailed(ILogger logger, Exception exception, Guid seriesId);

    [LoggerMessage(LogLevel.Warning, "Could not post the report of quiz round {RoundId}.")]
    static partial void LogReportFailed(ILogger logger, Exception exception, Guid roundId);

    [LoggerMessage(LogLevel.Warning, "Could not show the answer of quiz round {RoundId}.")]
    static partial void LogFailed(ILogger logger, Exception exception, Guid roundId);
}
