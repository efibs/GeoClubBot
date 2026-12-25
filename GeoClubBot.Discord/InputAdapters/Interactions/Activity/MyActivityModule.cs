using Configuration;
using Discord;
using Discord.Interactions;
using Discord.Interactions.Builders;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.UseCases.ClubMemberActivity;
using UseCases.UseCases.GeoGuessrAccountLinking;
using UseCases.UseCases.Strikes;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Activity;

[CommandContextType(InteractionContextType.Guild)]
[HelpFeature("activity", Emoji = "📊", Title = "Your activity", Order = 30,
    Summary = "Your streak, club missions and XP, and where you stand on the club's weekly requirements.")]
[HelpSection(1, "What the words mean", """
    - **XP:** what members earn for their club, by keeping the streak, finishing club missions and clearing boards.
    - **Rule XP:** the part of the XP that averages and swaps count: without the board-clear bonus, and with at most 3 club missions a week.
    - **Weekly check:** right after GeoGuessr's weekly board reset, I check whether every member met the club's requirements; whoever missed one gets a strike.
    - **Club mission:** a mission on the club's mission board. It counts for the member who claimed it.
    - **Daily claim:** each member can claim one club mission a day. `/club-stats board` shows when it resets.
    - **Member:** someone in one of our GeoGuessr clubs; a *member of the server* is anyone on this Discord server.
    """)]
[Group("my-activity", "Your streak, club missions and XP as a club member")]
public class MyActivityModule(
    ISender mediator,
    ILogger<MyActivityModule> logger,
    IOptions<ActivityViewsConfiguration> viewsConfig) : ClubBotInteractionModule(mediator, logger)
{
    public override void Construct(ModuleBuilder builder, InteractionService commandService) =>
        LastDaysOption.Limit(builder, viewsConfig.Value.MaxDaysBack);

    [SlashCommand("current-week", "Your streak, club missions and requirements since the last weekly check")]
    [HelpDetail("""
        The week the next weekly check judges:
        - XP earned, and your rule XP if it differs
        - streak days and club missions finished (those you claimed; helping doesn't count)
        - the requirements and where you stand, e.g. `✅ streak 6/6 · ❌ club missions 1/2`
        - the club missions of others you pressed **help out** on (for information only)
        - a day-by-day strip: 🟩 streak kept, ⬛ not kept, a digit for club missions finished that day
        Needs your account linked.
        """)]
    public Task CurrentWeek() =>
        ExecuteAsync(
            async ct =>
            {
                var geoGuessrUser = await Mediator
                    .Send(new GetLinkedGeoGuessrUserQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (geoGuessrUser.IsFailure)
                {
                    await SendNotLinkedAsync().ConfigureAwait(false);
                    return;
                }

                var activity = await Mediator
                    .Send(new GetActivityThisWeekQuery(geoGuessrUser.Value.UserId), ct)
                    .ConfigureAwait(false);

                await FollowupAsync(embed: BuildSelfEmbed(activity, "📅 Your Activity This Week", "✅ All requirements met — keep it up!").Build())
                    .ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to retrieve your current week activity (internal error). Please try again later. If the issue persists, please contact an admin.");

    [SlashCommand("last-days", "Your streak, club missions and XP over the last days")]
    [HelpDetail("It counts back from today instead of from the last weekly check, so no requirements. GeoGuessr's feed reaches back about two weeks. Needs your account linked.")]
    public Task LastDays(
        [Summary(LastDaysOption.Name, LastDaysOption.Description)]
        [MinValue(1)] int days = 7) =>
        ExecuteAsync(
            async ct =>
            {
                var geoGuessrUser = await Mediator
                    .Send(new GetLinkedGeoGuessrUserQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (geoGuessrUser.IsFailure)
                {
                    await SendNotLinkedAsync().ConfigureAwait(false);
                    return;
                }

                var activity = await Mediator
                    .Send(new GetActivityLastDaysQuery(geoGuessrUser.Value.UserId, days), ct)
                    .ConfigureAwait(false);

                await FollowupAsync(embed: BuildSelfEmbed(activity, $"📅 Your Activity — Last {days} Days", $"🔥 Perfect — streak kept on all {days} days!").Build())
                    .ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to retrieve your activity (internal error). Please try again later. If the issue persists, please contact an admin.");

    [SlashCommand("strikes", "Your active strikes, when they expire, and your excuses")]
    [HelpDetail("Only you see the answer. When you get a strike, I tell you in your private channel, or by direct message if you have none. Needs your account linked.")]
    public Task Strikes() =>
        ExecuteAsync(
            async ct =>
            {
                var geoGuessrUser = await Mediator
                    .Send(new GetLinkedGeoGuessrUserQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (geoGuessrUser.IsFailure)
                {
                    await SendNotLinkedAsync().ConfigureAwait(false);
                    return;
                }

                var own = await Mediator
                    .Send(new GetMemberStrikesAndExcusesQuery(geoGuessrUser.Value.UserId), ct)
                    .ConfigureAwait(false);

                await Context.Interaction
                    .SendPrivateListAsync(OwnStrikesFormatter.Render(own, DateTimeOffset.UtcNow))
                    .ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to retrieve your strikes (internal error). Please try again later. If the issue persists, please contact an admin.");

    private Task SendNotLinkedAsync() =>
        FollowupAsync("You have not yet linked your GeoGuessr account to this Discord account.\n\n" +
                      "Please use the '/gg-account link' command to start linking your GeoGuessr account.");

    private static EmbedBuilder BuildSelfEmbed(ClubMemberActivitySummary activity, string title, string perfectMessage) =>
        ActivityProgressFormatter.BuildActivityEmbed(
            activity,
            title,
            perfectMessage,
            activity.JoinedInPeriod ? $"⭐ You joined the club on {activity.JoinedDateTime:MMM d} — welcome aboard!" : null);
}
