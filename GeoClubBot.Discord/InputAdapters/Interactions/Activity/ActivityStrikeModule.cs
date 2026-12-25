using Configuration;
using Constants;
using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.UseCases.Strikes;

namespace GeoClubBot.Discord.InputAdapters.Interactions;

public partial class ActivityModule
{
    public partial class ActivityStrikeModule(
        ISender mediator,
        ILogger<ActivityStrikeModule> logger,
        IOptions<ActivityCheckerConfiguration> activityCheckerOptions) : ClubBotInteractionModule(mediator, logger)
    {
        private readonly TimeSpan _strikeDecayTimeSpan = activityCheckerOptions.Value.StrikeDecayTimeSpan;

        [SlashCommand("add", "Give a member a strike by hand")]
        public Task CreateStrikeAsync(
            [Autocomplete(typeof(MemberAutocompleteHandler))][Summary(description: "The member, as suggested")] string member,
            [Summary(description: "The strike's date, as YYYY-MM-DD; today if left out")]
            DateTime? strikeDate = null) =>
            // Deferred, because the member is messaged before this answers.
            ExecuteAsync(async ct =>
            {
                var now = DateTimeOffset.UtcNow;
                var date = StrikeDateOf(strikeDate, now);

                var user = await ReadPickedUserAsync(member, ct).ConfigureAwait(false);
                if (user is null)
                {
                    await FollowupErrorAsync(UnknownMemberMessage).ConfigureAwait(false);
                    return;
                }

                var result = await Mediator
                    .Send(new AddStrikeCommand(user.UserId, date), ct)
                    .ConfigureAwait(false);

                if (result.IsFailure)
                {
                    await FollowupErrorAsync($"The strike could not be added: {FriendlyMessageFor(result.Error)}")
                        .ConfigureAwait(false);
                    return;
                }

                await FollowupAsync(
                        StrikeAndExcuseMessages.StrikeAdded(user.Nickname, date, _strikeDecayTimeSpan, now))
                    .ConfigureAwait(false);
            });

        [SlashCommand("read", "The strikes a member has now")]
        public async Task ReadStrikesAsync(
            [Autocomplete(typeof(MemberAutocompleteHandler))][Summary(description: "The member, as suggested")] string member)
        {
            var result = await Mediator
                .Send(new ReadMemberStrikesQuery(member))
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                await RespondAsync(FriendlyMessageFor(result.Error), ephemeral: true).ConfigureAwait(false);
                return;
            }

            var strikeStatus = result.Value;
            var memberNickname = strikeStatus.MemberNickname;

            if (strikeStatus.Strikes.Count == 0)
            {
                await RespondAsync(StrikeAndExcuseMessages.NoStrikes(memberNickname),
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

            await Context.Interaction.SendPrivateListAsync(StrikeAndExcuseMessages.MemberStrikes(
                    memberNickname, strikeStatus.Strikes, _strikeDecayTimeSpan, DateTimeOffset.UtcNow))
                .ConfigureAwait(false);
        }

        [SlashCommand("read-all", "Every strike, expired and revoked ones included")]
        public async Task ReadAllStrikesAsync()
        {
            var strikes = await Mediator.Send(new ReadAllStrikesQuery()).ConfigureAwait(false);

            if (strikes.Count == 0)
            {
                await RespondAsync("There are no strikes.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

            await Context.Interaction.SendPrivateListAsync(
                    StrikeAndExcuseMessages.AllStrikes(strikes, _strikeDecayTimeSpan, DateTimeOffset.UtcNow))
                .ConfigureAwait(false);
        }

        [SlashCommand("read-relevant", "The strikes that still count")]
        public Task ReadAllRelevantStrikesAsync() =>
            ExecuteAsync(
                async ct =>
                {
                    var strikes = await Mediator
                        .Send(new ReadAllRelevantStrikesQuery(), ct)
                        .ConfigureAwait(false);

                    if (strikes.Count == 0)
                    {
                        await FollowupAsync("No member has a strike that still counts.",
                                ephemeral: true)
                            .ConfigureAwait(false);
                        return;
                    }

                    await Context.Interaction.SendPrivateListAsync(StrikeAndExcuseMessages.RelevantStrikes(strikes))
                        .ConfigureAwait(false);
                },
                ephemeral: true,
                failureMessage: "Reading relevant strikes failed: Internal error. Try again later. If the problem persists, please contact an admin.");

        [SlashCommand("revoke", "Revoke a strike")]
        public async Task RevokeStrikeAsync(
            [Autocomplete(typeof(ActiveStrikeIdAutocompleteHandler))][Summary(description: "The strike, as suggested")] string strikeId)
        {
            if (!Guid.TryParse(strikeId, out var strikeIdGuid))
            {
                await RespondAsync(StrikeAndExcuseMessages.PickAStrike, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator.Send(new RevokeStrikeCommand(strikeIdGuid)).ConfigureAwait(false);

            if (result.IsFailure)
            {
                await RespondAsync(FriendlyMessageFor(result.Error), ephemeral: true).ConfigureAwait(false);
                return;
            }

            await RespondAsync(StrikeAndExcuseMessages.StrikeRevoked(result.Value)).ConfigureAwait(false);
        }

        /// <summary>
        /// Opens the confirmation modal: the one typed confirmation, since it reaches every member (#657). Not
        /// routed through <see cref="ClubBotInteractionModule.ExecuteAsync"/>, which defers first — a modal has to
        /// be the interaction's immediate response.
        /// </summary>
        [SlashCommand("revoke-all", "Revoke every strike that is not revoked yet")]
        [HelpDetail(HelpDetailAttribute.AsksFirst)]
        public async Task RevokeAllStrikesAsync()
        {
            try
            {
                var strikes = await Mediator.Send(new ReadAllStrikesQuery()).ConfigureAwait(false);
                var count = strikes.Count(strike => strike.IsActive);
                if (count == 0)
                {
                    await RespondAsync(StrikeAndExcuseMessages.NoStrikesToRevoke, ephemeral: true).ConfigureAwait(false);
                    return;
                }

                await Context.Interaction
                    .RespondWithModalAsync<RevokeAllStrikesModal>(
                        ComponentIds.RevokeAllStrikesModalId,
                        modifyModal: modal => modal.WithTitle(StrikeAndExcuseMessages.RevokeAllTitle(count)))
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogRevokeAllModalOpenFailed(Logger, ex);
                await RespondAsync("Failed to open the confirmation form.", ephemeral: true).ConfigureAwait(false);
            }
        }

        [ModalInteraction(ComponentIds.RevokeAllStrikesModalId, true)]
        public async Task RevokeAllStrikesSubmittedAsync(RevokeAllStrikesModal modal)
        {
            if (!string.Equals(modal.ConfirmText.Trim(), "confirm", StringComparison.OrdinalIgnoreCase))
            {
                await RespondAsync("No strikes were revoked. To revoke all strikes please enter 'confirm' into the text box.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

            await ExecuteAsync(
                async ct =>
                {
                    var numRevoked = await Mediator.Send(new RevokeAllStrikesCommand(), ct).ConfigureAwait(false);

                    await FollowupAsync(numRevoked == 0
                            ? StrikeAndExcuseMessages.NoStrikesToRevoke
                            : $"Revoked **{numRevoked}** strike(s). Use `/member-activity strike unrevoke` to restore individual ones.")
                        .ConfigureAwait(false);
                },
                failureMessage: "Revoking all strikes failed: Internal error. Try again later. If the problem persists, please contact an admin.")
                .ConfigureAwait(false);
        }

        [SlashCommand("unrevoke", "Undo a strike's revocation")]
        public async Task UnrevokeStrikeAsync(
            [Autocomplete(typeof(RevokedStrikeIdAutocompleteHandler))][Summary(description: "The strike, as suggested")] string strikeId)
        {
            if (!Guid.TryParse(strikeId, out var strikeIdGuid))
            {
                await RespondAsync(StrikeAndExcuseMessages.PickAStrike, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator.Send(new UnrevokeStrikeCommand(strikeIdGuid)).ConfigureAwait(false);

            if (result.IsFailure)
            {
                await RespondAsync(FriendlyMessageFor(result.Error), ephemeral: true).ConfigureAwait(false);
                return;
            }

            await RespondAsync(StrikeAndExcuseMessages.StrikeUnrevoked(
                    result.Value, _strikeDecayTimeSpan, DateTimeOffset.UtcNow))
                .ConfigureAwait(false);
        }

        /// <summary>The typed date read as UTC, or the current UTC day.</summary>
        internal static DateTimeOffset StrikeDateOf(DateTime? typed, DateTimeOffset now) =>
            new(DateTime.SpecifyKind(typed ?? now.UtcDateTime.Date, DateTimeKind.Utc));

        [LoggerMessage(LogLevel.Error, "Failed to open the revoke-all-strikes modal.")]
        static partial void LogRevokeAllModalOpenFailed(ILogger logger, Exception ex);
    }
}
