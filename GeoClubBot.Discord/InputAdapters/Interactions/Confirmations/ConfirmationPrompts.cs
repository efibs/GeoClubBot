using System.Collections.Concurrent;
using Constants;
using Discord;
using Discord.Rest;
using FluentValidation;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;

/// <summary>
/// Keeps the open questions in memory: they last minutes, and after a restart a press only says that the
/// question is no longer open.
/// </summary>
public sealed partial class ConfirmationPrompts(TimeProvider timeProvider, ILogger<ConfirmationPrompts> logger)
    : IConfirmationPrompts
{
    /// <summary>How long a question can be answered. Discord lets the bot edit it for 15 minutes at most.</summary>
    public static readonly TimeSpan AnswerTime = TimeSpan.FromMinutes(5);

    public const string Canceled = "Canceled. Nothing was changed.";
    public const string Expired = "There was no answer in time, so nothing was changed.";
    public const string NoLongerOpen = "This question is no longer open. If nothing has changed yet, please start again.";
    public const string NotAsked = "Only the person who was asked can answer this.";
    public const string RightsChanged = "Your roles or permissions have changed since I asked, so nothing was changed. Please start again.";
    public const string Done = "Done.";

    private static readonly MessageComponent NoButtons = new ComponentBuilder().Build();

    private readonly ConcurrentDictionary<string, OpenQuestion> _open = new(StringComparer.Ordinal);

    public async Task AskAsync(IDiscordInteraction interaction, ConfirmationQuestion question)
    {
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(question);

        var id = Guid.NewGuid().ToString("N");
        // Open before it is shown, or a quick press would find nothing.
        _open[id] = new OpenQuestion(question, interaction.User.Id, question.IsOwnMatter ? null : Rights.Of(interaction.User));

        IUserMessage message;
        try
        {
            message = await interaction
                .FollowupAsync(question.Text, ephemeral: true, allowedMentions: AllowedMentions.None, components: Buttons(id))
                .ConfigureAwait(false);
        }
        catch
        {
            _open.TryRemove(id, out _);
            throw;
        }

        _ = ExpireAsync(id, message);
    }

    public async Task AnswerAsync(
        IDiscordInteraction interaction, string id, bool yes, ISender mediator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(interaction);

        if (_open.TryGetValue(id, out var asked) && asked.AskerId != interaction.User.Id)
        {
            await TellAsync(interaction, NotAsked).ConfigureAwait(false);
            return;
        }

        // Only one press, or the timeout, gets the question.
        if (!_open.TryRemove(id, out var open))
        {
            // The text stays: it may already say what the first press did.
            await interaction.ModifyOriginalResponseAsync(message => message.Components = NoButtons).ConfigureAwait(false);
            await TellAsync(interaction, NoLongerOpen).ConfigureAwait(false);
            return;
        }

        if (!yes)
        {
            await CloseAsync(interaction, Canceled).ConfigureAwait(false);
            return;
        }

        if (open.Rights is { } rights && !rights.StillHeldBy(interaction.User))
        {
            await CloseAsync(interaction, RightsChanged).ConfigureAwait(false);
            return;
        }

        await interaction.ModifyOriginalResponseAsync(message => message.Components = NoButtons).ConfigureAwait(false);
        await ShowAsync(interaction, await RunAsync(open.Question, mediator, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
    }

    private async Task<ConfirmationOutcome> RunAsync(
        ConfirmationQuestion question, ISender mediator, CancellationToken cancellationToken)
    {
        try
        {
            return await question.OnYes(mediator, cancellationToken).ConfigureAwait(false);
        }
        catch (ValidationException ex)
        {
            return ConfirmationOutcome.Private(InteractionFailureReply.ForException(ex));
        }
        catch (Exception ex)
        {
            LogActionFailed(logger, ex, question.Text);
            return ConfirmationOutcome.Private(question.FailureMessage);
        }
    }

    private static async Task ShowAsync(IDiscordInteraction interaction, ConfirmationOutcome outcome)
    {
        // The question is private and stays so; a public outcome is a message of its own.
        await CloseAsync(interaction, outcome.IsPublic ? Done : outcome.Messages[0]).ConfigureAwait(false);
        foreach (var message in outcome.Messages.Skip(outcome.IsPublic ? 0 : 1))
        {
            await interaction
                .FollowupAsync(message, ephemeral: !outcome.IsPublic, allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
        }
    }

    private async Task ExpireAsync(string id, IUserMessage message)
    {
        await Task.Delay(AnswerTime, timeProvider).ConfigureAwait(false);
        if (!_open.TryRemove(id, out _))
        {
            return;
        }

        try
        {
            // RestFollowupMessage hides ModifyAsync rather than overriding it: through IUserMessage the channel's
            // route would be used, which knows no private messages.
            await (message is RestFollowupMessage followup
                    ? followup.ModifyAsync(properties => Close(properties, Expired))
                    : message.ModifyAsync(properties => Close(properties, Expired)))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogExpiryNotShown(logger, ex);
        }
    }

    private static Task CloseAsync(IDiscordInteraction interaction, string text) =>
        interaction.ModifyOriginalResponseAsync(properties => Close(properties, text));

    private static void Close(MessageProperties properties, string text)
    {
        properties.Content = text;
        properties.Components = NoButtons;
        properties.AllowedMentions = AllowedMentions.None;
    }

    private static Task TellAsync(IDiscordInteraction interaction, string text) =>
        interaction.FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);

    internal static MessageComponent Buttons(string id) => new ComponentBuilder()
        .WithButton("Yes", $"{ComponentIds.ConfirmYesButtonId}:{id}", ButtonStyle.Danger)
        .WithButton("Cancel", $"{ComponentIds.ConfirmCancelButtonId}:{id}", ButtonStyle.Secondary)
        .Build();

    private sealed record OpenQuestion(ConfirmationQuestion Question, ulong AskerId, Rights? Rights);

    /// <summary>
    /// What the asker could do when asked. Discord decides who may use a command, by permissions and by roles or
    /// members the server's admins allow, and does not tell the bot which it was; so nothing held then may be
    /// missing now.
    /// </summary>
    private sealed record Rights(ulong Permissions, IReadOnlySet<ulong> RoleIds)
    {
        public static Rights? Of(IUser user) =>
            user is IGuildUser member ? new Rights(member.GuildPermissions.RawValue, member.RoleIds.ToHashSet()) : null;

        public bool StillHeldBy(IUser user) =>
            Of(user) is { } now && (Permissions & ~now.Permissions) == 0 && RoleIds.IsSubsetOf(now.RoleIds);
    }

    [LoggerMessage(LogLevel.Error, "A confirmed action failed. The question was: {Question}")]
    static partial void LogActionFailed(ILogger logger, Exception ex, string question);

    [LoggerMessage(LogLevel.Warning, "Could not close a confirmation nobody answered; its buttons do nothing any more.")]
    static partial void LogExpiryNotShown(ILogger logger, Exception ex);
}
