using System.Globalization;
using System.Text;
using Constants;
using Discord;
using Discord.Interactions;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.ReleaseNotes;
using Utilities;

namespace GeoClubBot.Discord.InputAdapters.Interactions.ReleaseNotes;

/// <summary>
/// Release notes for members (#573): the bot drafts them on the first start of a new version, and admins
/// publish, edit, regenerate or discard the draft with its buttons. <c>/release-notes-admin draft</c> makes one
/// on demand.
/// </summary>
/// <remarks>
/// Hidden from everyone but administrators by default; the use cases check the configured roles again, on the
/// command and on every button, since the draft channel may be visible to others.
/// </remarks>
[CommandContextType(InteractionContextType.Guild)]
[DefaultMemberPermissions(GuildPermission.Administrator)]
[HelpFeature("release-notes", Emoji = "🆕", Title = "Release notes", Order = 120, ShownWhen = HelpToggle.ReleaseNotes,
    Summary = "What's new in each version of the bot, drafted by the AI and approved by an admin.")]
[HelpSection(0, "How it works", """
    When a new version of the bot starts for the first time, I draft release notes for members from what changed since the last notes, and post the draft in the admins' channel. Nothing reaches members until an admin presses **Publish**. **Edit** changes the text, **Regenerate** has the AI write it again, **Discard** skips these notes for good. I ask you to confirm before I discard notes or replace a text an admin edited.
    """)]
[Group("release-notes-admin", "Draft the release notes for members")]
public partial class ReleaseNotesAdminModule(
    ISender mediator,
    ILogger<ReleaseNotesAdminModule> logger,
    IConfirmationPrompts confirmations)
    : ClubBotInteractionModule(mediator, logger)
{
    [SlashCommand("draft", "Draft release notes now, for the running version or the versions you name")]
    [HelpDetail("""
        Without versions, the notes cover everything since the last ones published or discarded, up to the running version, and replace a draft still waiting. Name `from` and `to` (release tags like `0.26.0`) to redo older notes. The draft is posted in the admins' channel for approval, as usual.
        """)]
    public Task DraftAsync(
        [Summary("from", "The release to count from, e.g. 0.26.0 (default: where the last notes ended)")] string? from = null,
        [Summary("to", "The release to announce, e.g. 0.27.0 (default: the running version)")] string? to = null) =>
        ExecuteAsync(async ct =>
        {
            var result = await Mediator.Send(new DraftReleaseNotesCommand(Context.User.Id, from, to), ct).ConfigureAwait(false);
            await FollowupAsync(result.IsFailure ? FriendlyMessageFor(result.Error) : DraftReply(result.Value), ephemeral: true,
                    allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
        }, ephemeral: true, failureMessage: "The release notes could not be drafted. Please check the logs.");

    [ComponentInteraction($"{ComponentIds.ReleaseNotesPublishButtonId}:*", ignoreGroupNames: true)]
    public Task PublishAsync(string id) =>
        ExecuteAsync(async ct =>
        {
            if (ParseId(id) is not { } notesId)
            {
                await FollowupAsync(UnknownNotes, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator.Send(new PublishReleaseNotesCommand(notesId, Context.User.Id), ct).ConfigureAwait(false);
            await FollowupAsync(
                    result.IsFailure
                        ? FriendlyMessageFor(result.Error)
                        : string.Create(CultureInfo.InvariantCulture, $"📣 Published in <#{result.Value.ChannelId}>."),
                    ephemeral: true,
                    allowedMentions: AllowedMentions.None)
                .ConfigureAwait(false);
        }, ephemeral: true, failureMessage: "The release notes could not be published. Please check the logs.");

    [ComponentInteraction($"{ComponentIds.ReleaseNotesDiscardButtonId}:*", ignoreGroupNames: true)]
    public Task DiscardAsync(string id) =>
        ExecuteAsync(async ct =>
        {
            if (ParseId(id) is not { } notesId)
            {
                await FollowupAsync(UnknownNotes, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var draft = await Mediator.Send(new ReadReleaseNotesDraftQuery(notesId, Context.User.Id), ct).ConfigureAwait(false);
            if (draft.IsFailure)
            {
                await FollowupFailureAsync(draft.Error).ConfigureAwait(false);
                return;
            }

            var discordUserId = Context.User.Id;
            await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                ReleaseNotesFormatter.DiscardQuestion(draft.Value),
                async (sender, token) =>
                {
                    var result = await sender.Send(new DiscardReleaseNotesCommand(notesId, discordUserId), token).ConfigureAwait(false);
                    return ConfirmationOutcome.Private(result.IsFailure
                        ? FriendlyMessageFor(result.Error)
                        : "🗑️ Discarded. The next notes start after this version; `/release-notes-admin draft` can still redo them.");
                },
                DiscardFailed)).ConfigureAwait(false);
        }, ephemeral: true, failureMessage: DiscardFailed);

    private const string DiscardFailed = "The release notes could not be discarded. Please check the logs.";

    [ComponentInteraction($"{ComponentIds.ReleaseNotesRegenerateButtonId}:*", ignoreGroupNames: true)]
    public Task RegenerateAsync(string id) =>
        ExecuteAsync(async ct =>
        {
            if (ParseId(id) is not { } notesId)
            {
                await FollowupAsync(UnknownNotes, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var draft = await Mediator.Send(new ReadReleaseNotesDraftQuery(notesId, Context.User.Id), ct).ConfigureAwait(false);
            if (draft.IsFailure)
            {
                await FollowupFailureAsync(draft.Error).ConfigureAwait(false);
                return;
            }

            var discordUserId = Context.User.Id;
            if (!draft.Value.WrittenByAdmin)
            {
                await FollowupAsync(await RegenerateAsync(Mediator, notesId, discordUserId, ct).ConfigureAwait(false), ephemeral: true)
                    .ConfigureAwait(false);
                return;
            }

            await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                ReleaseNotesFormatter.RegenerateQuestion(draft.Value),
                async (sender, token) =>
                    ConfirmationOutcome.Private(await RegenerateAsync(sender, notesId, discordUserId, token).ConfigureAwait(false)),
                RegenerateFailed)).ConfigureAwait(false);
        }, ephemeral: true, failureMessage: RegenerateFailed);

    private const string RegenerateFailed = "The release notes could not be written again. Please check the logs.";

    private static async Task<string> RegenerateAsync(ISender sender, int notesId, ulong discordUserId, CancellationToken ct)
    {
        var result = await sender.Send(new RegenerateReleaseNotesCommand(notesId, discordUserId), ct).ConfigureAwait(false);
        return result.IsFailure ? FriendlyMessageFor(result.Error)
            : result.Value.Problem is { } problem ? $"The notes stay as they were: {problem}."
            : "🔄 The AI wrote the notes again.";
    }

    // A form must be the interaction's first response, so the button is not deferred.
    [ComponentInteraction($"{ComponentIds.ReleaseNotesEditButtonId}:*", ignoreGroupNames: true)]
    public async Task EditAsync(string id)
    {
        try
        {
            if (ParseId(id) is not { } notesId)
            {
                await RespondAsync(UnknownNotes, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var text = await Mediator.Send(new ReadReleaseNotesTextQuery(notesId, Context.User.Id)).ConfigureAwait(false);
            if (text.IsFailure)
            {
                await RespondAsync(FriendlyMessageFor(text.Error), ephemeral: true).ConfigureAwait(false);
                return;
            }

            await Context.Interaction.RespondWithModalAsync(EditForm(notesId, text.Value)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogEditFormFailed(Logger, ex, id);
            await RespondAsync("The form could not be opened.", ephemeral: true).ConfigureAwait(false);
        }
    }

    [ModalInteraction($"{ComponentIds.ReleaseNotesEditModalId}:*", true)]
    public Task EditSubmittedAsync(string id, ReleaseNotesEditModal form) =>
        ExecuteAsync(async ct =>
        {
            if (ParseId(id) is not { } notesId)
            {
                await FollowupAsync(UnknownNotes, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator.Send(new EditReleaseNotesCommand(notesId, Context.User.Id, form.Text), ct).ConfigureAwait(false);
            await FollowupAsync(result.IsFailure ? FriendlyMessageFor(result.Error) : "✏️ The draft shows your text now.", ephemeral: true)
                .ConfigureAwait(false);
        }, ephemeral: true, failureMessage: "Your text could not be saved. Please check the logs.");

    private const string UnknownNotes = "Those are no release notes I know.";

    private static Modal EditForm(int notesId, string text) =>
        new ModalBuilder()
            .WithTitle("Edit the release notes")
            .WithCustomId(string.Create(CultureInfo.InvariantCulture, $"{ComponentIds.ReleaseNotesEditModalId}:{notesId}"))
            .AddLabel("Release notes", new TextInputBuilder()
                .WithCustomId(ComponentIds.ReleaseNotesTextInputId)
                .WithStyle(TextInputStyle.Paragraph)
                .WithMaxLength(ReleaseNotesEditModal.TextMaxLength)
                .WithRequired(true)
                .WithValue(text.Length > ReleaseNotesEditModal.TextMaxLength ? text[..ReleaseNotesEditModal.TextMaxLength] : text),
                "Discord markdown. Commands written as /name become clickable.")
            .Build();

    private static string DraftReply(ReleaseNotesDraftOutcome outcome)
    {
        var text = new StringBuilder();
        if (outcome is { Shown: true, DraftChannelId: { } channel })
        {
            text.Append(CultureInfo.InvariantCulture, $"📝 Drafted the notes for **{outcome.FromVersion} → {outcome.ToVersion}** in <#{channel}>.");
            if (outcome.WrittenBy == ReleaseNotesAuthor.TitleList && outcome.Problem is { } problem)
            {
                text.Append(CultureInfo.InvariantCulture, $" They list the changes' titles, because {problem}.");
            }
        }
        else
        {
            text.Append(CultureInfo.InvariantCulture, $"The notes for **{outcome.FromVersion} → {outcome.ToVersion}** could not be drafted");
            text.Append(outcome.Problem is { } problem ? $": {problem}." : ".");
            text.Append(" I'll try again on schedule.");
        }

        return text.ToString();
    }

    private static int? ParseId(string id) =>
        int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    [LoggerMessage(LogLevel.Error, "Failed to open the release notes form for {Id}.")]
    static partial void LogEditFormFailed(ILogger logger, Exception ex, string id);
}

/// <summary>Reads the Edit form back; the form itself is built with the draft's text in <see cref="ReleaseNotesAdminModule"/>.</summary>
public class ReleaseNotesEditModal : IModal
{
    /// <summary>Discord's limit for a text input.</summary>
    public const int TextMaxLength = 4000;

    public string Title => "Edit the release notes";

    [InputLabel("Release notes")]
    [ModalTextInput(ComponentIds.ReleaseNotesTextInputId, TextInputStyle.Paragraph, maxLength: TextMaxLength)]
    public string Text { get; set; } = string.Empty;
}
