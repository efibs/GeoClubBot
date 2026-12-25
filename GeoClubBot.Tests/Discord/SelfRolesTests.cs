using System.Net;
using Discord;
using Discord.Net;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.Services;
using NSubstitute;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class SelfRolesTests
{
    private static readonly SelfRoleSetting[] Settings =
    [
        new() { RoleId = 1, RoleEmoji = "🎯", RoleDescription = "Daily pings" },
        new() { RoleId = 2 },
        new() { RoleId = 3, RoleDescription = "Tournaments" }
    ];

    private static readonly SelfRoleList WithoutRole2 =
        SelfRoleList.Read(Settings, id => id == 2 ? null : $"Role {id}");

    [Fact]
    public void A_deleted_role_is_left_out_and_reported()
    {
        WithoutRole2.Available.Select(role => role.Name).Should().Equal("Role 1", "Role 3");
        WithoutRole2.MissingRoleIds.Should().Equal(2UL);
    }

    [Fact]
    public void The_message_lists_the_roles_that_exist() =>
        WithoutRole2.BuildMessage().Should().Be(
            $"# Select the roles you would like to have\nThe available roles are:\n🎯 Role 1: Daily pings{Environment.NewLine}\t   Role 3: Tournaments");

    [Fact]
    public void The_menu_offers_the_roles_that_exist_with_the_held_ones_ticked()
    {
        var menu = WithoutRole2.BuildMenu(42, new HashSet<ulong> { 3 })!;

        menu.MaxValues.Should().Be(2);
        menu.Options.Select(option => (option.Value, option.IsDefault)).Should().Equal(("1", false), ("3", true));
    }

    [Fact]
    public void There_is_no_menu_when_every_role_is_gone()
    {
        var none = SelfRoleList.Read(Settings, _ => null);

        none.BuildMenu(42, new HashSet<ulong>()).Should().BeNull();
        none.BuildMessage().Should().Be(SelfRoleList.NothingToPick);
    }

    [Fact]
    public async Task Picked_roles_are_given_and_the_others_taken()
    {
        var member = Member(2, 99);

        var update = await SelfRoleUpdate.ApplyAsync(member, [Role(1), Role(2), Role(3)], new HashSet<ulong> { 1 });

        update.Describe().ReplaceLineEndings("\n").Should().Be("## Updated your roles!\n- Added: Role 1\n- Removed: Role 2");
    }

    [Fact]
    public async Task Nothing_changed_is_said_when_the_member_kept_their_roles()
    {
        var member = Member(1);

        var update = await SelfRoleUpdate.ApplyAsync(member, [Role(1), Role(2)], new HashSet<ulong> { 1 });

        update.Describe().Should().Be("Nothing changed. Your roles are already as you picked them.");
        await member.DidNotReceiveWithAnyArgs().AddRoleAsync(default(IRole)!);
        await member.DidNotReceiveWithAnyArgs().RemoveRoleAsync(default(IRole)!);
    }

    [Fact]
    public async Task A_picked_role_deleted_since_the_menu_opened_does_not_stop_the_others()
    {
        var update = await SelfRoleUpdate.ApplyAsync(Member(), [Role(3)], new HashSet<ulong> { 2, 3 });

        update.Describe().ReplaceLineEndings("\n").Should()
            .Be("## Updated your roles!\n- Added: Role 3\n⚠️ One role you picked is no longer available.");
    }

    [Fact]
    public async Task A_role_discord_no_longer_knows_does_not_stop_the_others()
    {
        var member = Member();
        var deleted = Role(1);
        member.AddRoleAsync(deleted).Returns(Task.FromException(DiscordFailure(DiscordErrorCode.UnknownRole)));

        var update = await SelfRoleUpdate.ApplyAsync(member, [deleted, Role(3)], new HashSet<ulong> { 1, 3 });

        update.Added.Should().Equal("Role 3");
        update.Unavailable.Should().Be(1);
    }

    [Fact]
    public async Task Any_other_failure_is_not_taken_for_a_deleted_role()
    {
        var member = Member();
        var role = Role(1);
        member.AddRoleAsync(role).Returns(Task.FromException(DiscordFailure(DiscordErrorCode.InsufficientPermissions)));

        await FluentActions.Awaiting(() => SelfRoleUpdate.ApplyAsync(member, [role], new HashSet<ulong> { 1 }))
            .Should().ThrowAsync<HttpException>();
    }

    private static HttpException DiscordFailure(DiscordErrorCode code) =>
        new(HttpStatusCode.NotFound, Substitute.For<IRequest>(), code);

    private static IGuildUser Member(params ulong[] roleIds)
    {
        var member = Substitute.For<IGuildUser>();
        member.RoleIds.Returns(roleIds);
        return member;
    }

    private static IRole Role(ulong id)
    {
        var role = Substitute.For<IRole>();
        role.Id.Returns(id);
        role.Name.Returns($"Role {id}");
        return role;
    }
}
