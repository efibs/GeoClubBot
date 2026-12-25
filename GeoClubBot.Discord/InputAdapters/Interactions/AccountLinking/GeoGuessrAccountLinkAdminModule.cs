using Constants;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;

[CommandContextType(InteractionContextType.Guild)]
[DefaultMemberPermissions(GuildPermission.Administrator)]
[HelpFeature("linking")]
[Group("gg-account-link-admin", "Complete, cancel or undo members' account links")]
public partial class GeoGuessrAccountLinkAdminModule(
    ISender mediator,
    ILogger<GeoGuessrAccountLinkAdminModule> logger,
    IConfirmationPrompts confirmations) : ClubBotInteractionModule(mediator, logger)
{
    [SlashCommand("complete", "Complete a member's account link with the one-time password they sent you")]
    [HelpDetail("Usually quicker with the buttons on the request I post for admins.")]
    public Task CompleteAccountLinkingProcessAsync(
        [Summary(description: "The member who asked to link")] IUser discordUser,
        [Summary(description: "The password they sent you inside GeoGuessr")] string oneTimePassword) =>
        ExecuteAsync(
            async ct =>
            {
                if (await ReadOpenRequestAsync(discordUser, ct).ConfigureAwait(false) is not { } request)
                {
                    return;
                }

                var result = await Mediator
                    .Send(new CompleteAccountLinkingCommand(discordUser.Id, request.GeoGuessrUserId, oneTimePassword), ct)
                    .ConfigureAwait(false);

                await HandleLinkingEndedAsync(result).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to complete linking process (internal error).");

    [SlashCommand("cancel", "Cancel a member's pending account link")]
    [HelpDetail(HelpDetailAttribute.AsksFirst)]
    public Task CancelAccountLinkingProcessAsync(
        [Summary(description: "The member who asked to link")] IUser discordUser) =>
        ExecuteAsync(
            async ct =>
            {
                if (await ReadOpenRequestAsync(discordUser, ct).ConfigureAwait(false) is not { } request)
                {
                    return;
                }

                await AskToCancelAsync(request, NameOf(discordUser), knownAdminMessageId: null, ct).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: CancelFailed);

    private const string CancelFailed = "Failed to cancel linking process (internal error).";

    [SlashCommand("unlink", "Undo the link between a member's Discord and GeoGuessr accounts")]
    [HelpDetail(HelpDetailAttribute.AsksFirst)]
    public Task UnlinkAccountsSlashCommandAsync(
        [Summary(description: "The linked member")] IUser discordUser) =>
        ExecuteAsync(
            async ct =>
            {
                var linked = await Mediator
                    .Send(new GetLinkedGeoGuessrUserQuery(discordUser.Id), ct)
                    .ConfigureAwait(false);
                if (linked.IsFailure)
                {
                    await FollowupErrorAsync(AccountLinkingAdminReplies.NotLinked(NameOf(discordUser))).ConfigureAwait(false);
                    return;
                }

                var discordUserId = discordUser.Id;
                var displayName = NameOf(discordUser);
                var (geoGuessrUserId, nickname) = (linked.Value.UserId, linked.Value.Nickname);
                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    AccountLinkingAdminReplies.UnlinkQuestion(displayName, geoGuessrUserId, nickname),
                    async (sender, token) =>
                    {
                        // Fails when they were unlinked, or linked to another account, in the meantime.
                        var result = await sender
                            .Send(new UnlinkAccountsCommand(discordUserId, geoGuessrUserId), token)
                            .ConfigureAwait(false);
                        return ConfirmationOutcome.Private(result.IsSuccess
                            ? AccountLinkingAdminReplies.Unlinked(displayName, geoGuessrUserId, nickname)
                            : FriendlyMessageFor(result.Error));
                    },
                    UnlinkFailed)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: UnlinkFailed);

    private const string UnlinkFailed = "Failed to remove account link.";

    [SlashCommand("unlink-departed", "Unlink members who left the server while the bot was offline")]
    [HelpDetail("Also runs after every start-up. Cancels their pending requests too. Changes nothing when more " +
                "members look gone than the configured limit, unless `ignore-limit` is set. With `dry-run: False`, it names " +
                "them and asks you to confirm first.")]
    public Task UnlinkDepartedMembersAsync(
        [Summary("dry-run", "Only report who would be unlinked")]
        bool dryRun = true,
        [Summary("ignore-limit", "Go ahead even when more members look gone than the configured limit")]
        bool ignoreLimit = false) =>
        ExecuteAsync(
            async ct =>
            {
                // Looked up first either way, so the question can name who it is about.
                var preview = await Mediator
                    .Send(new UnlinkDepartedMembersCommand(DryRun: true, ignoreLimit), ct)
                    .ConfigureAwait(false);

                if (preview.IsFailure)
                {
                    await FollowupFailureAsync(preview.Error).ConfigureAwait(false);
                    return;
                }

                var report = preview.Value with { DryRun = dryRun };
                if (dryRun || report.StoppedByLimit || report.Departed.Count == 0)
                {
                    foreach (var message in DepartedMembersSweepFormatter.Report(report))
                    {
                        await FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None)
                            .ConfigureAwait(false);
                    }

                    return;
                }

                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    DepartedMembersSweepFormatter.Question(report),
                    async (sender, token) =>
                    {
                        // Asks Discord again, so whoever came back in the meantime stays linked.
                        var result = await sender
                            .Send(new UnlinkDepartedMembersCommand(DryRun: false, ignoreLimit), token)
                            .ConfigureAwait(false);
                        return result.IsSuccess
                            ? new ConfirmationOutcome(DepartedMembersSweepFormatter.Report(result.Value))
                            : ConfirmationOutcome.Private(FriendlyMessageFor(result.Error));
                    },
                    UnlinkDepartedFailed)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: UnlinkDepartedFailed);

    private const string UnlinkDepartedFailed = "Unlinking the members who left the server failed. Please check the logs.";

    // Button → modal interactions must use RespondWithModalAsync (an immediate response),
    // so they cannot be wrapped in ExecuteAsync, which would defer first.
    [ComponentInteraction($"{ComponentIds.GeoGuessrAccountLinkingCompleteButtonId}:*,*", true)]
    public async Task CompleteLinkingButtonPressedAsync(string discordUserIdString, string geoGuessrUserId)
    {
        try
        {
            var messageId = (Context.Interaction as SocketMessageComponent)?.Message?.Id;
            var modalId =
                $"{ComponentIds.GeoGuessrAccountLinkingCompleteModalId}:{discordUserIdString},{geoGuessrUserId},{messageId}";

            await Context.Interaction.RespondWithModalAsync<CompleteAccountLinkModal>(modalId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogOtpModalOpenFailed(Logger, ex, discordUserIdString, geoGuessrUserId);
            await RespondAsync("Failed to open one time password input modal.", ephemeral: true).ConfigureAwait(false);
        }
    }

    [ModalInteraction($"{ComponentIds.GeoGuessrAccountLinkingCompleteModalId}:*,*,*", true)]
    public Task CompleteLinkingPasswordSubmitted(string discordUserIdString, string geoGuessrUserId, string messageIdString, CompleteAccountLinkModal modal) =>
        ExecuteAsync(
            async ct =>
            {
                var discordUserId = ulong.Parse(discordUserIdString);

                var result = await Mediator
                    .Send(new CompleteAccountLinkingCommand(
                        discordUserId, geoGuessrUserId, modal.OneTimePassword, ParseMessageId(messageIdString)), ct)
                    .ConfigureAwait(false);

                var discordUser = Context.Guild.GetUser(discordUserId);
                await HandleLinkingEndedAsync(result).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to complete linking process (internal error).");

    [ComponentInteraction($"{ComponentIds.GeoGuessrAccountLinkingCancelButtonId}:*,*", true)]
    public Task CancelLinkingButtonPressedAsync(string discordUserIdString, string geoGuessrUserId) =>
        ExecuteAsync(
            async ct =>
            {
                var discordUserId = ulong.Parse(discordUserIdString);
                var displayName = Context.Guild.GetUser(discordUserId) is { } member
                    ? NameOf(member)
                    : $"Discord user {discordUserIdString}";

                var request = await Mediator
                    .Send(new GetOpenAccountLinkingRequestQuery(discordUserId), ct)
                    .ConfigureAwait(false);
                if (request.IsFailure || request.Value.GeoGuessrUserId != geoGuessrUserId)
                {
                    await FollowupErrorAsync(AccountLinkingAdminReplies.NoOpenRequest(displayName)).ConfigureAwait(false);
                    return;
                }

                var messageId = (Context.Interaction as SocketMessageComponent)?.Message?.Id;
                await AskToCancelAsync(request.Value, displayName, messageId, ct).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: CancelFailed);

    private async Task AskToCancelAsync(
        GeoGuessrAccountLinkingRequest request, string displayName, ulong? knownAdminMessageId, CancellationToken ct)
    {
        var (discordUserId, geoGuessrUserId) = (request.DiscordUserId, request.GeoGuessrUserId);
        var nicknames = await Mediator.Send(new ReadGeoGuessrNicknamesQuery([geoGuessrUserId]), ct).ConfigureAwait(false);

        await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
            AccountLinkingAdminReplies.CancelQuestion(displayName, geoGuessrUserId, nicknames.GetValueOrDefault(geoGuessrUserId)),
            async (sender, token) =>
            {
                // The use case deletes the request's message and DMs the member (#542), so this only answers.
                var result = await sender
                    .Send(new CancelAccountLinkingCommand(
                        discordUserId, geoGuessrUserId, AccountLinkingCanceledBy.Admin, knownAdminMessageId), token)
                    .ConfigureAwait(false);
                return ConfirmationOutcome.Private(result.IsSuccess
                    ? AccountLinkingAdminReplies.For(AccountLinkingAdminReplies.Canceled, result.Value)
                    : FriendlyMessageFor(result.Error));
            },
            CancelFailed)).ConfigureAwait(false);
    }

    /// <summary>The member's open request, or <c>null</c> after telling the admin that there is none.</summary>
    private async Task<GeoGuessrAccountLinkingRequest?> ReadOpenRequestAsync(IUser discordUser, CancellationToken ct)
    {
        var request = await Mediator
            .Send(new GetOpenAccountLinkingRequestQuery(discordUser.Id), ct)
            .ConfigureAwait(false);
        if (request.IsSuccess)
        {
            return request.Value;
        }

        await FollowupErrorAsync(AccountLinkingAdminReplies.NoOpenRequest(NameOf(discordUser))).ConfigureAwait(false);
        return null;
    }

    // Someone who left can still be given by id; Discord then sends the user, but no member.
    private static string NameOf(IUser user) =>
        (user as IGuildUser)?.DisplayName ?? user.GlobalName ?? user.Username;

    // The use case deletes the request's message (#542) and DMs the member (#545), so this only answers.
    private async Task HandleLinkingEndedAsync(Result<AccountLinkingCompleted> result)
    {
        try
        {
            await FollowupAsync(
                    result.IsSuccess
                        ? AccountLinkingAdminReplies.For(AccountLinkingAdminReplies.Completed, result.Value.MemberTold)
                        : FriendlyMessageFor(result.Error),
                    ephemeral: true)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogCompleteReplyFailed(Logger, ex);
        }
    }

    private static ulong? ParseMessageId(string messageIdString) =>
        ulong.TryParse(messageIdString, out var messageId) ? messageId : null;

    [LoggerMessage(LogLevel.Error,
        "Error while trying to open one time password input modal for linking request between discord user {DiscordUserId} on GeoGuessr account {GeoGuessrUserId}.")]
    static partial void LogOtpModalOpenFailed(ILogger logger, Exception ex, string discordUserId, string geoGuessrUserId);

    [LoggerMessage(LogLevel.Warning, "Replying to the admin who completed an account linking request failed.")]
    static partial void LogCompleteReplyFailed(ILogger logger, Exception ex);
}
