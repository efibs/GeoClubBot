using Configuration;
using FluentAssertions;
using GeoClubBot.Guides;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using Xunit;

namespace GeoClubBot.Tests.Api;

public sealed class GuideAccessTests
{
    private const ulong UserId = 4242UL;
    private const ulong RoleId = 7UL;

    private readonly IDiscordMemberPermissionAccess _permissions = Substitute.For<IDiscordMemberPermissionAccess>();

    private readonly DiscordActivityConfiguration _config = new()
    {
        Guides =
        [
            new GuideConfiguration { Key = "closed", Name = "Closed" },
            new GuideConfiguration { Key = "open", Name = "Open", RoleIds = [RoleId] }
        ]
    };

    private GuideAccess Access(string environmentName = "Production")
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName = environmentName;

        return new GuideAccess(_permissions, environment, Options.Create(_config));
    }

    private void GrantByRole() => _permissions
        .IsAdministratorOrHasAnyRoleAsync(UserId, Arg.Is<IReadOnlyCollection<ulong>>(roles => roles.Contains(RoleId)), Arg.Any<CancellationToken>())
        .Returns(true);

    [Fact]
    public async Task A_member_reads_only_the_guides_of_their_roles()
    {
        GrantByRole();

        (await Access().ReadableByAsync(UserId)).Select(g => g.Key).Should().Equal("open");
        (await Access().FindReadableAsync("open", UserId)).Should().NotBeNull();
        (await Access().FindReadableAsync("closed", UserId)).Should().BeNull();
    }

    [Fact]
    public async Task Without_role_or_gateway_nothing_can_be_read()
    {
        (await Access().ReadableByAsync(UserId)).Should().BeEmpty();
        (await Access().FindReadableAsync("open", UserId)).Should().BeNull();
    }

    [Fact]
    public async Task An_unknown_key_finds_nothing()
    {
        GrantByRole();

        (await Access().FindReadableAsync("OPEN", UserId)).Should().BeNull();
    }

    [Theory]
    [InlineData("Development", true, 2)]
    [InlineData("Development", false, 0)]
    [InlineData("Production", true, 0)]
    public async Task The_dev_user_reads_everything_only_in_development_and_as_admin(string environment, bool isAdmin, int expected)
    {
        _config.DevUserId = UserId;
        _config.DevUserIsAdmin = isAdmin;

        (await Access(environment).ReadableByAsync(UserId)).Should().HaveCount(expected);
    }
}
