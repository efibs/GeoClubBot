using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.ClubMemberActivity;

namespace GeoClubBot.Discord.InputAdapters.Interactions;

public partial class ActivityModule
{
    public partial class ActivityStatisticsModule(
        ISender mediator,
        ILogger<ActivityStatisticsModule> logger) : ClubBotInteractionModule(mediator, logger)
    {
        // What the weekly report averages by default, too (ActivityChecker:AverageXpHistoryDepth).
        private const int DefaultChecks = 4;

        [SlashCommand("member", "A member's average, median, best and lowest XP per weekly check")]
        public Task ReadPlayerStatisticsAsync(
            [Autocomplete(typeof(MemberAutocompleteHandler))][Summary(description: "The member, as suggested")] string member) =>
            ExecuteAsync(
                async ct =>
                {
                    var result = await Mediator.Send(new PlayerStatisticsQuery(member), ct).ConfigureAwait(false);

                    if (result.IsFailure)
                    {
                        await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                        return;
                    }

                    await FollowupAsync(embed: ActivityStatisticsFormatter.BuildMemberEmbed(result.Value).Build(), ephemeral: true)
                        .ConfigureAwait(false);
                },
                ephemeral: true,
                failureMessage: "Failed to read the statistics. Please try again later.");

        [SlashCommand("club", "How a club's members compare in their average XP per weekly check")]
        public Task ReadClubStatisticsAsync(
            [Autocomplete(typeof(ClubAutocompleteHandler))][Summary(description: "The club; the main club if left out")] string? club = null) =>
            ExecuteAsync(
                async ct =>
                {
                    if (!ClubOption.TryParse(club, out var clubId))
                    {
                        await FollowupErrorAsync(ClubOption.UnknownClubMessage).ConfigureAwait(false);
                        return;
                    }

                    var result = await Mediator.Send(new ClubStatisticsQuery(clubId), ct).ConfigureAwait(false);

                    if (result.IsFailure)
                    {
                        await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                        return;
                    }

                    await FollowupAsync(embed: ActivityStatisticsFormatter.BuildClubEmbed(result.Value).Build(), ephemeral: true)
                        .ConfigureAwait(false);
                },
                ephemeral: true,
                failureMessage: "Failed to read the statistics. Please try again later.");

        [SlashCommand("member-history", "A chart of a member's XP over the weekly checks")]
        public Task ReadPlayerHistoryAsync(
            [Autocomplete(typeof(MemberAutocompleteHandler))][Summary(description: "The member, as suggested")] string member,
            [MinValue(1)][Summary("weekly-checks", "How many weekly checks to show at most")] int checks = DefaultChecks,
            [Autocomplete(typeof(ClubAutocompleteHandler))][Summary(description: "The club; the member's current club if left out")] string? club = null) =>
            ExecuteAsync(
                async ct =>
                {
                    if (!ClubOption.TryParse(club, out var clubId))
                    {
                        await FollowupAsync(ClubOption.UnknownClubMessage, ephemeral: true).ConfigureAwait(false);
                        return;
                    }

                    var result = await Mediator
                        .Send(new RenderPlayerActivityQuery(member, checks, clubId), ct)
                        .ConfigureAwait(false);

                    if (result.IsFailure)
                    {
                        await FollowupAsync(result.Error.Message, ephemeral: true).ConfigureAwait(false);
                        return;
                    }

                    using var history = result.Value;
                    await FollowupWithFileAsync(history.Plot, $"{history.Nickname} history.png", ActivityStatisticsFormatter.DescribeHistory(history.Nickname, checks),
                        ephemeral: true).ConfigureAwait(false);
                },
                ephemeral: true,
                failureMessage: "Failed to draw the chart. Please try again later. If the problem persists, please contact an admin.");

        [SlashCommand("average-leaderboard", "Members ranked by their average rule XP over the last weekly checks")]
        public Task ReadAverageLeaderboardAsync(
            [Autocomplete(typeof(ClubAutocompleteHandler))][Summary(description: "The club; the main club if left out")] string? club = null,
            [MinValue(1)][Summary("weekly-checks", "How many weekly checks the average covers")] int checks = DefaultChecks) =>
            ExecuteAsync(
                async ct =>
                {
                    if (!ClubOption.TryParse(club, out var clubId))
                    {
                        await FollowupAsync(ClubOption.UnknownClubMessage, ephemeral: true).ConfigureAwait(false);
                        return;
                    }

                    var (leaderboard, resolvedClubName) = await Mediator
                        .Send(new GetActivityLeaderboardQuery(clubId, checks), ct)
                        .ConfigureAwait(false);

                    if (resolvedClubName is null)
                    {
                        await FollowupAsync(ClubOption.UnknownClubMessage, ephemeral: true).ConfigureAwait(false);
                        return;
                    }

                    if (leaderboard!.Count == 0)
                    {
                        await FollowupAsync(ActivityStatisticsFormatter.DescribeEmptyLeaderboard(resolvedClubName, checks), ephemeral: true).ConfigureAwait(false);
                        return;
                    }

                    await Context.Interaction.SendPrivateListAsync(
                        ActivityStatisticsFormatter.BuildLeaderboard(resolvedClubName, leaderboard, checks)).ConfigureAwait(false);
                },
                ephemeral: true,
                failureMessage: "Failed to read the leaderboard. Please try again later.");
    }
}
