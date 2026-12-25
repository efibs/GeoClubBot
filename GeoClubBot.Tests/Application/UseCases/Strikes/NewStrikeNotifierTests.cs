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

    private static readonly ActivityRequirementResult Streak = new(ClubXpActivityKind.DailyChallengeOrDuel, 4, 6, 6);
    private static readonly ActivityRequirementResult Missions = new(ClubXpActivityKind.BoardMission, 1, 2, 2);

    private readonly List<(ulong DiscordUserId, string Message)> _sent = [];
    private readonly IDiscordMessageAccess _channels = Substitute.For<IDiscordMessageAccess>();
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
    public async Task AMemberWithAPrivateChannel_IsToldThere_AndOnlyTheyArePinged()
    {
        ArrangeMember(discordUserId: 7, channelId: 70);
        ArrangeMember(discordUserId: 3, channelId: 30, userId: "user-3");

        await CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);
        await NotifyAfterCheckAsync(Status(3, targetAchieved: false));

        await AssertPostedAsync(channelId: 70, discordUserId: 7);
        await AssertPostedAsync(channelId: 30, discordUserId: 3);
        _sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AFailedPostInThePrivateChannel_FallsBackToADirectMessage()
    {
        ArrangeMember(discordUserId: 7, channelId: 70);
        _channels.SendMessageAsync(default!, default, default(MessageMentions)!)
            .ReturnsForAnyArgs<ulong>(_ => throw new InvalidOperationException("channel deleted"));

        await CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);

        _sent.Should().ContainSingle().Which.DiscordUserId.Should().Be(7UL);
    }

    [Fact]
    public async Task SomeoneInNoClub_GetsADirectMessage_NotOneInTheirArchivedChannel()
    {
        ArrangeMember(discordUserId: 7, channelId: 70, inClub: false);

        await CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);

        _sent.Should().ContainSingle();
        _channels.ReceivedCalls().Should().BeEmpty();
    }

    private Task AssertPostedAsync(ulong channelId, ulong discordUserId) =>
        _channels.Received(1).SendMessageAsync(
            Arg.Is<string>(m => m.StartsWith($"<@{discordUserId}>") && m.Contains("strike")),
            channelId,
            Arg.Is<MessageMentions>(m => m.UserIds.Single() == discordUserId && m.RoleIds.Count == 0 && !m.Everyone),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task AddedByAdmin_NeverThrows()
    {
        _members.ReadClubMemberByUserIdAsync(default!).ReturnsForAnyArgs<ClubMember?>(_ => throw new InvalidOperationException("db"));

        var act = () => CreateNotifier().NotifyAddedByAdminAsync(ClubMemberStrike.Create("u", Now), CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public Task Texts() => VerifyXunit.Verifier.Verify(string.Join("\n\n----------\n\n",
        StrikeTexts.MissedWeeklyCheck("My_Club", [Streak], null, 1, 2, Now.AddDays(60)),
        StrikeTexts.MissedWeeklyCheck("Club", [Streak, Missions], null, 2, 2, Now.AddDays(60)),
        StrikeTexts.MissedWeeklyCheck("Club", [Streak, Missions, new(null, 160, 200, 200)], null, 2, 2, Now.AddDays(60)),
        StrikeTexts.MissedWeeklyCheck("Club", [new(ClubXpActivityKind.BoardMission, 0, 1, 2)], "Excused", 3, 2, Now.AddDays(60)),
        StrikeTexts.AddedByAdmin(Now, 2, 2, Now.AddDays(60))));

    private void ArrangeMember(ulong? discordUserId, ulong? channelId = null, bool inClub = true, string userId = "u")
    {
        var member = ClubMember.Create(GeoGuessrUser.Create(userId, "Nick", discordUserId), Guid.NewGuid(), 0, Now);
        member.SetPrivateTextChannelId(channelId);
        if (!inClub)
        {
            member.SyncFromApi(null, 0, Now);
        }

        _members.ReadClubMemberByUserIdAsync(userId, Arg.Any<CancellationToken>()).Returns(member);
        _mediator.Send(Arg.Any<GetMemberStrikesAndExcusesQuery>(), Arg.Any<CancellationToken>())
            .Returns(new MemberStrikesAndExcuses(2, [new ActiveStrike(Now, Now.AddDays(60))], []));
    }

    private Task NotifyAfterCheckAsync(params ClubMemberActivityStatus[] statuses) =>
        CreateNotifier().NotifyAfterCheckAsync(statuses, "Club", 2, Now, CancellationToken.None);

    private NewStrikeNotifier CreateNotifier() =>
        new(_channels, _directMessages, _members, _mediator, new ActivityCheckerConfigurationBuilder().BuildOptions(),
            new FakeTimeProvider(Now), NullLogger<NewStrikeNotifier>.Instance);

    private static ClubMemberActivityStatus Status(ulong? discordUserId, bool targetAchieved) =>
        new("Nick", $"user-{discordUserId}", targetAchieved, 0, 1, false, 0, null, DiscordUserId: discordUserId);
}
