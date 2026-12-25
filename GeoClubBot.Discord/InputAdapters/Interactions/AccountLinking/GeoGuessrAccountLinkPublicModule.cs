using Configuration;
using Constants;
using Discord;
using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.UseCases.GeoGuessrAccountLinking;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;

[CommandContextType(InteractionContextType.Guild)]
[HelpFeature("linking", Emoji = "🔗", Title = "Account linking", Order = 10,
    Summary = "Link your Discord account to your GeoGuessr account; many features need it.")]
[Group("gg-account", "Link your Discord account to your GeoGuessr account")]
public partial class GeoGuessrAccountLinkPublicModule(
    ISender mediator,
    ILogger<GeoGuessrAccountLinkPublicModule> logger,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingOptions,
    IConfirmationPrompts confirmations) : ClubBotInteractionModule(mediator, logger)
{
    [SlashCommand("link", "Link your Discord account to your GeoGuessr account")]
    [HelpDetail("""
        To get the link: GeoGuessr → **Profile** → the share button left of *EDIT AVATAR* → copy.
        I reply with a one-time password and whom to send it to, as a direct message **inside GeoGuessr** (not on Discord). Once an admin confirms it, I let you know.
        """)]
    public Task StartLinkingProcessAsync(
        [Summary(description: "Your GeoGuessr profile link or user id, like https://www.geoguessr.com/user/62c353a2…")]
        string shareProfileLink) =>
        ExecuteAsync(
            async ct =>
            {
                if (!GeoGuessrProfileLink.TryParseUserId(shareProfileLink, out var geoGuessrUserId))
                {
                    await ReplyPrivatelyAsync(AccountLinkingMemberReplies.WrongLink).ConfigureAwait(false);
                    return;
                }

                var linkedDiscordUserId = await Mediator
                    .Send(new GetLinkedDiscordUserIdQuery(geoGuessrUserId), ct)
                    .ConfigureAwait(false);

                if (linkedDiscordUserId.IsSuccess)
                {
                    // Whoever it is linked to may be missing from the server cache, or have left.
                    var linkedId = linkedDiscordUserId.Value;
                    await ReplyPrivatelyAsync(linkedId == Context.User.Id
                            ? AccountLinkingMemberReplies.AlreadyLinkedToYou
                            : AccountLinkingMemberReplies.LinkedToSomeoneElse(
                                linkedId, Context.Guild.GetUser(linkedId)?.DisplayName))
                        .ConfigureAwait(false);
                    return;
                }

                var linkedGeoGuessrUser = await Mediator
                    .Send(new GetLinkedGeoGuessrUserQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (linkedGeoGuessrUser.IsSuccess)
                {
                    await ReplyPrivatelyAsync(AccountLinkingMemberReplies.YouAreLinkedToAnother(linkedGeoGuessrUser.Value.Nickname))
                        .ConfigureAwait(false);
                    return;
                }

                var openRequest = await Mediator
                    .Send(new GetOpenAccountLinkingRequestQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (openRequest.IsSuccess)
                {
                    var existing = openRequest.Value;
                    await ReplyPrivatelyAsync(existing.GeoGuessrUserId == geoGuessrUserId
                            ? AccountLinkingMemberReplies.NextSteps(
                                geoGuessrUserId, existing.OneTimePassword, _admins, alreadyStarted: true)
                            : AccountLinkingMemberReplies.OtherRequestOpen(existing.GeoGuessrUserId))
                        .ConfigureAwait(false);
                    return;
                }

                var startResult = await Mediator
                    .Send(new StartAccountLinkingCommand(Context.User.Id, geoGuessrUserId), ct)
                    .ConfigureAwait(false);

                if (startResult.IsFailure)
                {
                    await FollowupFailureAsync(startResult.Error).ConfigureAwait(false);
                    return;
                }

                await ReplyPrivatelyAsync(AccountLinkingMemberReplies.NextSteps(
                        geoGuessrUserId, startResult.Value, _admins, alreadyStarted: false))
                    .ConfigureAwait(false);

                // The request stands and the member has their password, so a failure here must not tell
                // them that linking failed; an admin can still complete it by command or dashboard.
                try
                {
                    await SendAdminAccountLinkingStartedMessageAsync(geoGuessrUserId).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogAdminMessageFailed(Logger, ex, Context.User.Id);
                }
            },
            ephemeral: true,
            failureMessage: "Linking your account failed because of an internal error. Please try again later. If it keeps failing, contact an admin.");

    [SlashCommand("cancel", "Cancel your own open request to link your account")]
    [HelpDetail("For example to start over with another GeoGuessr account. An existing link stays; only an admin can undo it. " + HelpDetailAttribute.AsksFirst)]
    public Task CancelOwnLinkingRequestAsync() =>
        ExecuteAsync(
            async ct =>
            {
                // Looked up by who runs the command, so nobody can cancel someone else's request.
                var openRequest = await Mediator
                    .Send(new GetOpenAccountLinkingRequestQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (openRequest.IsFailure)
                {
                    await ReplyPrivatelyAsync(AccountLinkingMemberReplies.NothingToCancel).ConfigureAwait(false);
                    return;
                }

                var discordUserId = Context.User.Id;
                var geoGuessrUserId = openRequest.Value.GeoGuessrUserId;
                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    AccountLinkingMemberReplies.CancelQuestion(geoGuessrUserId),
                    async (sender, token) =>
                    {
                        var result = await sender
                            .Send(new CancelAccountLinkingCommand(
                                discordUserId, geoGuessrUserId, AccountLinkingCanceledBy.Member), token)
                            .ConfigureAwait(false);

                        // It can only have ended in the meantime.
                        return ConfirmationOutcome.Private(result.IsSuccess
                            ? AccountLinkingMemberReplies.Canceled
                            : AccountLinkingMemberReplies.NothingToCancel);
                    },
                    CancelFailed,
                    IsOwnMatter: true)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: CancelFailed);

    private const string CancelFailed =
        "Canceling your request failed because of an internal error. Please try again later. If it keeps failing, contact an admin.";

    private Task ReplyPrivatelyAsync(string text) =>
        FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);

    private async Task SendAdminAccountLinkingStartedMessageAsync(string geoGuessrUserId)
    {
        var executingUser = Context.User;
        var displayName = (executingUser as IGuildUser)?.DisplayName ?? executingUser.Username;
        var adminTextChannel = Context.Guild.GetTextChannel(_accountLinkingAdminChannelId)
                               ?? throw new InvalidOperationException(
                                   $"The account linking admin channel {_accountLinkingAdminChannelId} was not found.");

        var completeButtonId = $"{ComponentIds.GeoGuessrAccountLinkingCompleteButtonId}:{executingUser.Id},{geoGuessrUserId}";
        var cancelButtonId = $"{ComponentIds.GeoGuessrAccountLinkingCancelButtonId}:{executingUser.Id},{geoGuessrUserId}";
        var profileUrl = GeoGuessrProfileLink.For(geoGuessrUserId);

        var completeButton = new ComponentBuilder()
            .WithButton("Complete", completeButtonId)
            .WithButton("Cancel", cancelButtonId, style: ButtonStyle.Danger)
            .WithButton("Open profile", style: ButtonStyle.Link, url: profileUrl)
            .Build();

        var nickname = await ReadNicknameAsync(geoGuessrUserId).ConfigureAwait(false);

        var adminMessage = await adminTextChannel
            .SendMessageAsync(
                AccountLinkingAdminReplies.RequestStarted(executingUser.Id, displayName, geoGuessrUserId, nickname),
                allowedMentions: AllowedMentions.None,
                components: completeButton).ConfigureAwait(false);

        // Remembered so the message can be deleted if the member leaves before an admin acts (#539).
        // A failure here only costs that clean-up, so it must not tell the member their link failed.
        try
        {
            await Mediator
                .Send(new RecordAccountLinkingAdminMessageCommand(executingUser.Id, geoGuessrUserId, adminMessage.Id))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogAdminMessageRecordFailed(Logger, ex, executingUser.Id);
        }
    }

    /// <summary>The account's nickname; <c>null</c> when it cannot be read, which must not stop the admins' message.</summary>
    private async Task<string?> ReadNicknameAsync(string geoGuessrUserId)
    {
        try
        {
            var nicknames = await Mediator
                .Send(new ReadGeoGuessrNicknamesQuery([geoGuessrUserId]))
                .ConfigureAwait(false);
            return nicknames.GetValueOrDefault(geoGuessrUserId);
        }
        catch (Exception ex)
        {
            LogNicknameUnreadable(Logger, ex, geoGuessrUserId);
            return null;
        }
    }

    [LoggerMessage(LogLevel.Warning,
        "Could not read the nickname of GeoGuessr user {GeoGuessrUserId} for the admins; their user id is shown instead.")]
    static partial void LogNicknameUnreadable(ILogger logger, Exception ex, string geoGuessrUserId);

    [LoggerMessage(LogLevel.Warning,
        "Could not record the admin message of the linking request of Discord user {DiscordUserId}; it will not be deleted if they leave.")]
    static partial void LogAdminMessageRecordFailed(ILogger logger, Exception ex, ulong discordUserId);

    [LoggerMessage(LogLevel.Error,
        "Could not tell the admins about the linking request of Discord user {DiscordUserId}; the request itself was made.")]
    static partial void LogAdminMessageFailed(ILogger logger, Exception ex, ulong discordUserId);

    private readonly ulong _accountLinkingAdminChannelId = accountLinkingOptions.Value.AdminChannelId;

    private readonly IReadOnlyList<AccountLinkingAdmin> _admins = accountLinkingOptions.Value.Admins;
}
