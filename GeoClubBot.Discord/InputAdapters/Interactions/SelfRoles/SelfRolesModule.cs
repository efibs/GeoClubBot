using System.Collections.Concurrent;
using Configuration;
using Constants;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Entities;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeoClubBot.Discord.InputAdapters.Interactions.SelfRoles;

[CommandContextType(InteractionContextType.Guild)]
[HelpFeature("self-roles", Emoji = "🎭", Title = "Self-roles", Order = 80, ShownWhen = HelpToggle.SelfRoles,
    Summary = "Give yourself optional roles, such as notification opt-ins, without asking an admin.")]
[Group("self-roles", "Give yourself optional roles")]
public partial class SelfRolesModule(ISender mediator, ILogger<SelfRolesModule> logger, IOptions<SelfRolesConfiguration> selfRolesOptions)
    : ClubBotInteractionModule(mediator, logger)
{
    [SlashCommand("select", "Pick the optional roles you want")]
    [HelpDetail("Opens a private menu with the roles you have already ticked; I tell you what changed.")]
    public Task SelectSelfRolesSlashCommandAsync() =>
        ExecuteAsync(
            _ => HandleSelectSelfRolesStartedAsync(),
            ephemeral: true,
            failureMessage: "Failed to open self role selection. Please try again later. If the issue persists, please contact an admin.");

    [ComponentInteraction(ComponentIds.SelfRolesSelectButtonId, ignoreGroupNames: true)]
    public Task SelectSelfRolesButtonPressedAsync() =>
        ExecuteAsync(
            _ => HandleSelectSelfRolesStartedAsync(),
            ephemeral: true,
            failureMessage: "Failed to open self role selection. Please try again later. If the issue persists, please contact an admin.");

    [ComponentInteraction($"{ComponentIds.SelfRolesSelectMenuId}:*", ignoreGroupNames: true)]
    public Task HandleSelfRolesSelectionAsync(string userId, string[] selectedRoleIdStrings) =>
        ExecuteAsync(
            _ => HandleSelectionAsync(userId, selectedRoleIdStrings),
            ephemeral: true,
            failureMessage: "Failed to update self roles. Please try again later. If the issue persists, please contact an admin.");

    private async Task HandleSelectionAsync(string userId, string[] selectedRoleIdStrings)
    {
        if (Context.User.Id.ToString() != userId)
        {
            await FollowupAsync("You can’t confirm someone else’s roles.", ephemeral: true).ConfigureAwait(false);
            return;
        }

        var guildUser = (SocketGuildUser)Context.User;
        ReadSelfRoles(guildUser.Guild);

        var update = await SelfRoleUpdate
            .ApplyAsync(
                guildUser,
                guildUser.Guild.Roles.Where(r => _assignableRoleIds.Contains(r.Id)).ToList(),
                selectedRoleIdStrings.Select(ulong.Parse).ToHashSet())
            .ConfigureAwait(false);

        await FollowupAsync(update.Describe(), ephemeral: true).ConfigureAwait(false);
    }

    private async Task HandleSelectSelfRolesStartedAsync()
    {
        var user = Context.Interaction.User as SocketGuildUser
            ?? throw new InvalidOperationException("User is not a SocketGuildUser");

        var menu = ReadSelfRoles(user.Guild).BuildMenu(user.Id, user.Roles.Select(x => x.Id).ToHashSet());
        if (menu is null)
        {
            await FollowupAsync(SelfRoleList.NothingToPick, ephemeral: true).ConfigureAwait(false);
            return;
        }

        var component = new ComponentBuilder()
            .WithSelectMenu(menu);

        await FollowupAsync("## Select your roles below:", components: component.Build(), ephemeral: true).ConfigureAwait(false);
    }

    private SelfRoleList ReadSelfRoles(SocketGuild guild)
    {
        var roles = SelfRoleList.Read(_selfRoleSettings, id => guild.GetRole(id)?.Name);

        // Once per role and start: a warning may be forwarded to a Discord channel, and members open the menu often.
        foreach (var roleId in roles.MissingRoleIds.Where(id => ReportedMissingRoleIds.TryAdd(id, true)))
        {
            LogSelfRoleMissing(Logger, roleId);
        }

        return roles;
    }

    private static readonly ConcurrentDictionary<ulong, bool> ReportedMissingRoleIds = new();

    private readonly List<SelfRoleSetting> _selfRoleSettings = selfRolesOptions.Value.Roles;

    private readonly HashSet<ulong> _assignableRoleIds = selfRolesOptions.Value.Roles
        .Select(rs => rs.RoleId)
        .ToHashSet();

    [LoggerMessage(LogLevel.Warning, "The self-role {RoleId} no longer exists on the server; members cannot pick it. Remove it from SelfRoles:Roles.")]
    static partial void LogSelfRoleMissing(ILogger logger, ulong roleId);
}
