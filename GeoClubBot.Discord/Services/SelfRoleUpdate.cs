using System.Text;
using Discord;
using Discord.Net;

namespace GeoClubBot.Discord.Services;

/// <summary>What a member's choice in the self-roles menu changed.</summary>
/// <param name="Unavailable">How many picked roles could not be given because they no longer exist.</param>
public sealed record SelfRoleUpdate(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, int Unavailable)
{
    /// <summary>
    /// Gives the member the picked roles and takes the others. The menu may be older than a role's deletion,
    /// so a role that is gone is counted, and the others are still changed.
    /// </summary>
    /// <param name="assignableRoles">The configured self-roles the server has.</param>
    public static async Task<SelfRoleUpdate> ApplyAsync(
        IGuildUser member, IReadOnlyCollection<IRole> assignableRoles, IReadOnlySet<ulong> pickedRoleIds)
    {
        var added = new List<string>();
        var removed = new List<string>();
        var unavailable = pickedRoleIds.Count(id => assignableRoles.All(role => role.Id != id));
        var heldRoleIds = member.RoleIds.ToHashSet();

        foreach (var role in assignableRoles)
        {
            var picked = pickedRoleIds.Contains(role.Id);
            if (picked == heldRoleIds.Contains(role.Id))
            {
                continue;
            }

            try
            {
                await (picked ? member.AddRoleAsync(role) : member.RemoveRoleAsync(role)).ConfigureAwait(false);
                (picked ? added : removed).Add(role.Name);
            }
            catch (HttpException ex) when (ex.DiscordCode == DiscordErrorCode.UnknownRole)
            {
                // Deleted a moment ago. One to be taken away is gone from the member as well.
                unavailable += picked ? 1 : 0;
            }
        }

        return new SelfRoleUpdate(added, removed, unavailable);
    }

    public string Describe()
    {
        var text = new StringBuilder();

        if (Added.Count == 0 && Removed.Count == 0)
        {
            text.AppendLine(Unavailable == 0 ? "Nothing changed. Your roles are already as you picked them." : "Nothing changed.");
        }
        else
        {
            text.AppendLine("## Updated your roles!");
        }

        if (Added.Count > 0)
        {
            text.AppendLine($"- Added: {string.Join(", ", Added)}");
        }

        if (Removed.Count > 0)
        {
            text.AppendLine($"- Removed: {string.Join(", ", Removed)}");
        }

        if (Unavailable > 0)
        {
            text.AppendLine(Unavailable == 1
                ? "⚠️ One role you picked is no longer available."
                : $"⚠️ {Unavailable} roles you picked are no longer available.");
        }

        return text.ToString().TrimEnd();
    }
}
