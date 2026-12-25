using System.Text;
using Constants;
using Discord;
using Entities;

namespace GeoClubBot.Discord.Services;

/// <summary>A configured self-role the server still has.</summary>
public sealed record AvailableSelfRole(SelfRoleSetting Setting, string Name);

/// <summary>
/// The self-roles members can pick: the configured ones that still exist on the server. A role deleted there
/// is left out, so it stops neither the others nor the bot's start (#658); the caller logs
/// <see cref="MissingRoleIds"/> for the operator.
/// </summary>
public sealed record SelfRoleList(IReadOnlyList<AvailableSelfRole> Available, IReadOnlyList<ulong> MissingRoleIds)
{
    public const string NothingToPick = "There are no roles to choose from right now.";

    /// <param name="nameOf">The name of a role of the server, or null when it does not exist.</param>
    public static SelfRoleList Read(IEnumerable<SelfRoleSetting> settings, Func<ulong, string?> nameOf)
    {
        var available = new List<AvailableSelfRole>();
        var missing = new List<ulong>();

        foreach (var setting in settings)
        {
            if (nameOf(setting.RoleId) is { } name)
            {
                available.Add(new AvailableSelfRole(setting, name));
            }
            else
            {
                missing.Add(setting.RoleId);
            }
        }

        return new SelfRoleList(available, missing);
    }

    /// <summary>The public message above the button that opens the menu.</summary>
    public string BuildMessage()
    {
        if (Available.Count == 0)
        {
            return NothingToPick;
        }

        var message = new StringBuilder("# Select the roles you would like to have\nThe available roles are:\n");

        foreach (var (setting, name) in Available)
        {
            message.Append(string.IsNullOrWhiteSpace(setting.RoleEmoji) ? "\t  " : setting.RoleEmoji);
            message.Append(' ');
            message.Append(name);

            if (!string.IsNullOrWhiteSpace(setting.RoleDescription))
            {
                message.Append(": ");
                message.Append(setting.RoleDescription);
            }

            message.AppendLine();
        }

        return message.ToString().Trim();
    }

    /// <summary>The menu a member picks from, with the roles they have ticked; null when there is none to pick.</summary>
    public SelectMenuBuilder? BuildMenu(ulong userId, IReadOnlySet<ulong> heldRoleIds)
    {
        if (Available.Count == 0)
        {
            return null;
        }

        var menu = new SelectMenuBuilder()
            .WithCustomId($"{ComponentIds.SelfRolesSelectMenuId}:{userId}")
            .WithPlaceholder("Select your roles...")
            .WithMinValues(0)
            .WithMaxValues(Available.Count);

        foreach (var (setting, name) in Available)
        {
            menu.AddOption(new SelectMenuOptionBuilder(
                name,
                setting.RoleId.ToString(),
                description: setting.RoleDescription,
                isDefault: heldRoleIds.Contains(setting.RoleId),
                emote: string.IsNullOrWhiteSpace(setting.RoleEmoji) ? null : Emoji.Parse(setting.RoleEmoji)));
        }

        return menu;
    }
}
