using Configuration;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;

namespace GeoClubBot.Discord.OutputAdapters;

/// <summary>
/// What the bot offers on this server, for the release notes (#573): the commands and switches of
/// <c>/help</c>'s manual, plus the features that have no command of their own.
/// </summary>
public sealed class DiscordBotFeatureDirectory(
    IBotManual manual,
    IOptions<AiConfiguration> ai,
    IOptions<AiClueOfTheDayConfiguration> clueOfTheDay,
    IOptions<WebsiteConfiguration> website,
    IOptions<ClubApplicationNotificationsConfiguration> clubApplications,
    IOptions<DiscordActivityConfiguration> discordActivity,
    IOptions<MissionBoardAlertsConfiguration> missionBoardAlerts,
    IOptions<SwapSuggestionsConfiguration> swapSuggestions) : IBotFeatureDirectory
{
    public BotFeatureOverview Read()
    {
        var features = manual.AllFeatures();

        var commands = features
            .Where(feature => manual.IsOn(feature.ShownWhen))
            .SelectMany(feature => feature.Commands)
            .Where(command => command.Kind == ManualCommandKind.Slash && manual.IsOn(command.ShownWhen))
            .Select(command => new BotCommandSummary(command.Name, command.RequiredPermission is not null))
            .DistinctBy(command => command.Path)
            .ToList();

        var turnedOff = features
            .Where(feature => !manual.IsOn(feature.ShownWhen))
            .Select(feature => new BotFeatureSummary(feature.Title, feature.Summary))
            .Concat(FeaturesWithoutCommands().Where(feature => !feature.On).Select(feature => feature.Summary))
            .ToList();

        return new BotFeatureOverview(commands, turnedOff);
    }

    /// <summary>Features that work without a command, so the manual knows nothing of them.</summary>
    private IEnumerable<(bool On, BotFeatureSummary Summary)> FeaturesWithoutCommands()
    {
        yield return (ai.Value.Active && clueOfTheDay.Value.Enabled,
            new BotFeatureSummary("Clue of the day", "A daily clue from the guides, posted in a channel."));
        yield return (website.Value.Enabled,
            new BotFeatureSummary("Club website stats", "The live club stats the club's website shows."));
        yield return (clubApplications.Value.Enabled,
            new BotFeatureSummary("Club application notifications", "Admins are told of new applications to the clubs."));
        yield return (discordActivity.Value.Enabled,
            new BotFeatureSummary("Activity dashboard", "The activity dashboard opened inside Discord."));
        yield return (missionBoardAlerts.Value.Enabled,
            new BotFeatureSummary("Mission board alerts", "Alerts about board missions that hold the club up."));
        yield return (swapSuggestions.Value.Enabled,
            new BotFeatureSummary("Swap suggestions", "Suggested swaps between the clubs after the weekly check."));
    }
}
