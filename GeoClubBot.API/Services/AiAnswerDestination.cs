using Discord;

namespace GeoClubBot.Services;

/// <summary>
/// Where the messages of an answer go. Nothing the model writes may ping anyone, so every destination
/// sends with <see cref="AllowedMentions.None"/>.
/// </summary>
internal interface IAiAnswerDestination
{
    /// <param name="replyTarget">The message to reply to, where the destination has replies.</param>
    Task<IUserMessage> SendAsync(IUserMessage? replyTarget, string text, IReadOnlyList<Embed> embeds);

    /// <inheritdoc cref="SendAsync"/>
    Task<IUserMessage> SendFilesAsync(IUserMessage? replyTarget, IReadOnlyList<FileAttachment> files, string text, IReadOnlyList<Embed> embeds);
}

/// <summary>Messages of a channel, everyone in it sees them.</summary>
internal sealed class ChannelAnswerDestination(IMessageChannel channel) : IAiAnswerDestination
{
    /// <summary>A reply to <paramref name="replyTarget"/>, or a plain message of the channel when there is none.</summary>
    public Task<IUserMessage> SendAsync(IUserMessage? replyTarget, string text, IReadOnlyList<Embed> embeds) =>
        replyTarget is not null
            ? replyTarget.ReplyAsync(
                text,
                embeds: embeds.Count > 0 ? [.. embeds] : null,
                allowedMentions: AllowedMentions.None)
            : channel.SendMessageAsync(
                text,
                embeds: embeds.Count > 0 ? [.. embeds] : null,
                allowedMentions: AllowedMentions.None);

    /// <summary>
    /// Sent through the channel, because Discord.Net's <c>ReplyAsync</c> takes no attachments; the message
    /// reference keeps it a reply.
    /// </summary>
    public Task<IUserMessage> SendFilesAsync(
        IUserMessage? replyTarget, IReadOnlyList<FileAttachment> files, string text, IReadOnlyList<Embed> embeds) =>
        channel.SendFilesAsync(
            files,
            text,
            embeds: [.. embeds],
            allowedMentions: AllowedMentions.None,
            messageReference: replyTarget is null ? null : new MessageReference(replyTarget.Id));
}

/// <summary>Ephemeral follow-ups of a command: only the member who ran it sees them, and there is nothing to reply to.</summary>
internal sealed class PrivateAnswerDestination(IDiscordInteraction interaction) : IAiAnswerDestination
{
    public Task<IUserMessage> SendAsync(IUserMessage? replyTarget, string text, IReadOnlyList<Embed> embeds) =>
        interaction.FollowupAsync(
            text,
            embeds: embeds.Count > 0 ? [.. embeds] : null,
            ephemeral: true,
            allowedMentions: AllowedMentions.None);

    public Task<IUserMessage> SendFilesAsync(
        IUserMessage? replyTarget, IReadOnlyList<FileAttachment> files, string text, IReadOnlyList<Embed> embeds) =>
        interaction.FollowupWithFilesAsync(
            files,
            text,
            embeds: [.. embeds],
            ephemeral: true,
            allowedMentions: AllowedMentions.None);
}
