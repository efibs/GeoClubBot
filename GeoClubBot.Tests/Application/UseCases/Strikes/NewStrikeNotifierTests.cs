using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.Strikes;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.Strikes;

public sealed class NewStrikeNotifierTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly List<(ulong DiscordUserId, string Message)> _sent = [];
    private readonly IDiscordDirectMessageAccess _directMessages = Substitute.For<IDiscordDirectMessageAccess>();
    private readonly IClubMemberRepository _members = Substitute.For<IClubMemberRepository>();
    private readonly ISender _mediator = Substitute.For<ISender>();

    public NewStrikeNotifierTests()
    {
        _directMessages.SendDirectMessageAsync(default, default!).ReturnsForAnyArgs(call =>
        {
            _sent.Add((call.Arg<ulong>(), call.Arg<string>()));
            return Result.Success();
        });
    }

    [Fact]
    public async Task AfterACheck_TellsOnlyLinkedMembersWhoGotAStrike()
    {
        await NotifyAfterCheckAsync(
            Status(1, targetAchieved: true), Status(null, targetAchieved: false), Status(3, targetAchieved: false));

        _sent.Select(s => s.DiscordUserId).Should().Equal(3UL);
    }

    [Fact]
    public async Task AfterACheck_OneFailingMember_DoesNotKeepTheOthersFromBeingTold()
    {
        _directMessages.SendDirectMessageAsync(1, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Error.Forbidden(DiscordDmErrorCodes.Disabled, "closed"));
        _directMessages.SendDirectMessageAsync(2, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Result>(_ => throw new HttpRequestException("Discord"));

        await NotifyAfterCheckAsync(
            Status(1, targetAchieved: false), Status(2, targetAchieved: false), Status(3, targetAchieved: false));

        _sent.Select(s => s.DiscordUserId).Should().Contain(3UL);
    }

    [Fact]
    public async Task AddedByAdmin_SaysSo_WithTheCountIncludingIt()
    {
        ArrangeMember(discordUserId: 7);

        await CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);

        _sent.Should().ContainSingle().Which.Should().Match<(ulong DiscordUserId, string Message)>(s =>
            s.DiscordUserId == 7 && s.Message.Contains("An admin gave you a strike") && s.Message.Contains("1 of 2 strikes"));
    }

    [Fact]
    public async Task AddedByAdmin_TellsNobody_WhenTheMemberIsNotLinked()
    {
        ArrangeMember(discordUserId: null);

        await CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);

        _sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AddedByAdmin_TellsNobody_WhenTheStrikeHasAlreadyExpired()
    {
        ArrangeMember(discordUserId: 7);

        await CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now.AddYears(-1)), CancellationToken.None);

        _sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AddedByAdmin_NeverThrows()
    {
        _members.ReadClubMemberByUserIdAsync(default!).ReturnsForAnyArgs<ClubMember?>(_ => throw new InvalidOperationException("db"));

        var act = () => CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public Task Texts() => VerifyXunit.Verifier.Verify(string.Join("\n\n----------\n\n",
        StrikeTexts.MissedWeeklyCheck("My_Club", "streak 4/6 · club missions 1/2", null, 1, 2, Now.AddDays(60)),
        StrikeTexts.MissedWeeklyCheck("Club", "club missions 0/1", "Excused", 3, 2, Now.AddDays(60)),
        StrikeTexts.AddedByAdmin(Now, 2, 2, Now.AddDays(60))));

    private void ArrangeMember(ulong? discordUserId)
    {
        _members.ReadClubMemberByUserIdAsync("u", Arg.Any<CancellationToken>())
            .Returns(ClubMember.Create(GeoGuessrUser.Create("u", "Nick", discordUserId), Guid.NewGuid(), 0, Now));
        _mediator.Send(Arg.Any<GetMemberStrikesAndExcusesQuery>(), Arg.Any<CancellationToken>())
            .Returns(new MemberStrikesAndExcuses(2, [new ActiveStrike(Now, Now.AddDays(60))], []));
    }

    private Task NotifyAfterCheckAsync(params ClubMemberActivityStatus[] statuses) =>
        CreateNotifier().NotifyAfterCheckAsync(statuses, "Club", 2, Now, CancellationToken.None);

    private NewStrikeNotifier CreateNotifier() =>
        new(_directMessages, _members, _mediator, new ActivityCheckerConfigurationBuilder().BuildOptions(),
            new FakeTimeProvider(Now), NullLogger<NewStrikeNotifier>.Instance);

    private static ClubMemberActivityStatus Status(ulong? discordUserId, bool targetAchieved) =>
        new("Nick", $"user-{discordUserId}", targetAchieved, 0, 1, false, 0, null, DiscordUserId: discordUserId);
}
