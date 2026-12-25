using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.ClubMemberActivity;
using UseCases.UseCases.Excuses;

namespace GeoClubBot.Discord.InputAdapters.Interactions;

public partial class ActivityModule
{
    public partial class ActivityExcuseModule(
        ISender mediator,
        ILogger<ActivityExcuseModule> logger,
        IConfirmationPrompts confirmations) : ClubBotInteractionModule(mediator, logger)
    {
        [SlashCommand("add", "Excuse a member from the weekly check between two dates")]
        [HelpDetail("Both days count. An excused member's targets shrink by the days excused.")]
        public async Task AddExcuseAsync(
            [Autocomplete(typeof(MemberAutocompleteHandler))][Summary(description: "The member, as suggested")] string member,
            [Summary(description: "The first day, as YYYY-MM-DD")]
            DateTime from,
            [Summary(description: "The last day, as YYYY-MM-DD")]
            DateTime to)
        {
            // Add one day to the to time and subtract a tick so that the day still counts.
            to = to.AddDays(1).AddTicks(-1);

            from = DateTime.SpecifyKind(from, DateTimeKind.Utc);
            to = DateTime.SpecifyKind(to, DateTimeKind.Utc);

            if (from >= to)
            {
                await RespondAsync("The excuse was not added: its first day lies after its last day.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

            var user = await ReadPickedUserAsync(member).ConfigureAwait(false);
            if (user is null)
            {
                await RespondAsync(UnknownMemberMessage, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator
                .Send(new AddExcuseCommand(user.UserId, from, to))
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                await RespondAsync($"The excuse could not be added: {FriendlyMessageFor(result.Error)}",
                    ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                await RespondAsync(StrikeAndExcuseMessages.ExcuseAdded(user.Nickname, from, to)).ConfigureAwait(false);
            }
        }

        [SlashCommand("update", "Change the dates of an excuse")]
        public async Task UpdateExcuseAsync(
            [Autocomplete(typeof(ExcuseIdAutocompleteHandler))][Summary(description: "The excuse, as suggested")] string excuseId,
            [Summary(description: "The new first day, as YYYY-MM-DD")]
            DateTime from,
            [Summary(description: "The new last day, as YYYY-MM-DD")]
            DateTime to)
        {
            if (!Guid.TryParse(excuseId, out var excuseIdGuid))
            {
                await RespondAsync(StrikeAndExcuseMessages.PickAnExcuse, ephemeral: true).ConfigureAwait(false);
                return;
            }

            // Add one day to the to time and subtract a tick so that the day still counts.
            to = to.AddDays(1).AddTicks(-1);

            from = DateTime.SpecifyKind(from, DateTimeKind.Utc);
            to = DateTime.SpecifyKind(to, DateTimeKind.Utc);

            if (from >= to)
            {
                await RespondAsync("The excuse was not changed: its first day lies after its last day.",
                    ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator
                .Send(new UpdateExcuseCommand(excuseIdGuid, from, to))
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                await RespondAsync(FriendlyMessageFor(result.Error), ephemeral: true).ConfigureAwait(false);
                return;
            }

            await RespondAsync(StrikeAndExcuseMessages.ExcuseUpdated(result.Value)).ConfigureAwait(false);
        }

        [SlashCommand("remove", "Remove an excuse")]
        [HelpDetail(HelpDetailAttribute.AsksFirst)]
        public Task RemoveExcuseAsync(
            [Autocomplete(typeof(ExcuseIdAutocompleteHandler))][Summary(description: "The excuse, as suggested")] string excuseId) =>
            // Private, as the question is; what was removed is then said to everyone.
            ExecuteAsync(async ct =>
            {
                if (!Guid.TryParse(excuseId, out var excuseIdGuid))
                {
                    await FollowupErrorAsync(StrikeAndExcuseMessages.PickAnExcuse).ConfigureAwait(false);
                    return;
                }

                var excuse = await Mediator.Send(new ReadExcuseQuery(excuseIdGuid), ct).ConfigureAwait(false);
                if (excuse.IsFailure)
                {
                    await FollowupFailureAsync(excuse.Error).ConfigureAwait(false);
                    return;
                }

                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    StrikeAndExcuseMessages.RemoveExcuseQuestion(excuse.Value),
                    async (sender, token) =>
                    {
                        var result = await sender.Send(new RemoveExcuseCommand(excuseIdGuid), token).ConfigureAwait(false);
                        return result.IsSuccess
                            ? ConfirmationOutcome.Public(StrikeAndExcuseMessages.ExcuseRemoved(result.Value))
                            : ConfirmationOutcome.Private(FriendlyMessageFor(result.Error));
                    },
                    RemoveFailed)).ConfigureAwait(false);
            }, ephemeral: true, failureMessage: RemoveFailed);

        private const string RemoveFailed = "The excuse could not be removed. Please try again later.";

        [SlashCommand("read", "A member's excuses")]
        public async Task ReadExcusesAsync(
            [Autocomplete(typeof(MemberAutocompleteHandler))][Summary(description: "The member, as suggested")] string member)
        {
            var user = await ReadPickedUserAsync(member).ConfigureAwait(false);
            if (user is null)
            {
                await RespondAsync(UnknownMemberMessage, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var memberNickname = user.Nickname;
            var excuses = await Mediator.Send(new ReadExcusesQuery(user.UserId)).ConfigureAwait(false);

            if (excuses.Count == 0)
            {
                await RespondAsync(StrikeAndExcuseMessages.NoExcuses(memberNickname), ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                await Context.Interaction.SendPrivateListAsync(
                    StrikeAndExcuseMessages.MemberExcuses(memberNickname, excuses, DateTimeOffset.UtcNow))
                    .ConfigureAwait(false);
            }
        }

        [SlashCommand("read-all", "Every excuse, past ones included")]
        public async Task ReadExcusesAsync()
        {
            var excuses = await Mediator.Send(new ReadExcusesQuery()).ConfigureAwait(false);

            if (excuses.Count == 0)
            {
                await RespondAsync("There are no excuses.", ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                await Context.Interaction.SendPrivateListAsync(StrikeAndExcuseMessages.AllExcuses(excuses, DateTimeOffset.UtcNow))
                    .ConfigureAwait(false);
            }
        }

        [SlashCommand("read-relevant", "The excuses that count now or start soon")]
        public async Task ReadRelevantExcusesAsync(
            [Summary(description: "How many days ahead an excuse may start")] int upcomingExcusesNumDays = 7)
        {
            var lastActivityCheckTime = await Mediator.Send(new GetLastCheckTimeQuery()).ConfigureAwait(false);
            var result = await Mediator
                .Send(new ReadRelevantExcusesQuery(upcomingExcusesNumDays, lastActivityCheckTime))
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                await RespondAsync(FriendlyMessageFor(result.Error), ephemeral: true).ConfigureAwait(false);
                return;
            }

            var excuses = result.Value;

            if (excuses.Count == 0)
            {
                await RespondAsync("No excuse counts now or starts soon.", ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                await Context.Interaction.SendPrivateListAsync(StrikeAndExcuseMessages.RelevantExcuses(excuses))
                    .ConfigureAwait(false);
            }
        }
    }
}
