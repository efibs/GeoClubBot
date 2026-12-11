namespace UseCases.OutputPorts.Discord;

/// <summary>What the bot offers on this server, as the release notes may tell it (#573).</summary>
public interface IBotFeatureDirectory
{
    BotFeatureOverview Read();
}

/// <param name="Commands">The slash commands of the features switched on, so the notes name real ones.</param>
/// <param name="TurnedOff">Features switched off here, whose changes members would not see.</param>
public sealed record BotFeatureOverview(IReadOnlyList<BotCommandSummary> Commands, IReadOnlyList<BotFeatureSummary> TurnedOff)
{
    public static readonly BotFeatureOverview Empty = new([], []);
}

/// <param name="Path">The full path without the slash, e.g. <c>random country</c>.</param>
/// <param name="AdminsOnly">Whether only admins (or members with a permission) may run it.</param>
public sealed record BotCommandSummary(string Path, bool AdminsOnly);

public sealed record BotFeatureSummary(string Title, string Summary);
