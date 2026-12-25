using Discord.Interactions.Builders;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Activity;

/// <summary>
/// The <c>days</c> option of the last-days commands. Its limit is configured
/// (<c>ActivityViews:MaxDaysBack</c>), which <c>[MaxValue]</c> cannot read, so the modules set it while they
/// are built (#646).
/// </summary>
internal static class LastDaysOption
{
    public const string Name = "days";

    public const string Description = "How many days back to include";

    /// <summary>Caps the option of every command in <paramref name="module"/> and says so in its description.</summary>
    public static void Limit(ModuleBuilder module, int maxDaysBack)
    {
        foreach (var option in module.SlashCommands.SelectMany(command => command.Parameters).Where(p => p.Name == Name))
        {
            option.WithMaxValue(maxDaysBack).WithDescription($"{Description}, up to {maxDaysBack}");

            // Leaving the option out must not ask for more than the limit either.
            if (option.DefaultValue is int days && days > maxDaysBack)
            {
                option.DefaultValue = maxDaysBack;
            }
        }
    }
}
