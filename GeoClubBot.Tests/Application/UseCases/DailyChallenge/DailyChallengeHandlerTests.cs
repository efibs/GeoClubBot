using System.Text.Json;
using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.DailyChallenge;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.DailyChallengeTests;

/// <summary>
/// The daily challenge runs in three phases — reward the previous challenges, create the next ones,
/// publish both — and the phases must not be able to take each other down. These tests fail each
/// phase in turn and pin what still happens: what is announced, what is persisted, and which
/// challenges stay active so the next run can recover.
/// </summary>
public sealed class DailyChallengeHandlerTests : IDisposable
{
    private const ulong TextChannelId = 5;
    private const ulong AdminChannelId = 77;
    private const string Hard = "Hard";
    private const string Easy = "Easy";

    private static readonly Guid MainClubId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly IGeoGuessrClientFactory _factory = Substitute.For<IGeoGuessrClientFactory>();
    private readonly IGeoGuessrClient _client = Substitute.For<IGeoGuessrClient>();
    private readonly IClubChallengeRepository _challenges = Substitute.For<IClubChallengeRepository>();
    private readonly IDiscordMessageAccess _discord = Substitute.For<IDiscordMessageAccess>();
    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly string _configFilePath = Path.Combine(Path.GetTempPath(), $"challenges-{Guid.NewGuid():N}.json");

    /// <summary>The messages the handler posted, in order.</summary>
    private readonly List<string> _postedMessages = [];

    /// <summary>The notices the handler sent to the admin channel, in order.</summary>
    private readonly List<string> _adminNotices = [];

    public DailyChallengeHandlerTests()
    {
        _factory.CreateClient(MainClubId).Returns(_client);
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .Returns(new PostChallengeResponseDto { Token = "new-token" });
        _client.ReadHighscoresAsync(Arg.Any<string>(), Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores());
        _challenges.ReadLatestClubChallengeLinksAsync(Arg.Any<CancellationToken>()).Returns([]);

        _discord.SendMessageAsync(Arg.Any<string>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                _postedMessages.Add(callInfo.ArgAt<string>(0));
                return Task.CompletedTask;
            });

        _discord.SendMessageAsync(
                Arg.Any<string>(), AdminChannelId, MessageMentions.None, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                _adminNotices.Add(callInfo.ArgAt<string>(0));
                return 1UL;
            });

        WriteConfiguration((Hard, 2), (Easy, 1));
    }

    public void Dispose() => File.Delete(_configFilePath);

    // ---- Happy path -------------------------------------------------------

    [Fact]
    public async Task Handle_RewardsCreatesAndPublishes()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"), (Easy, 1, "old-easy"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("player-1"));

        await HandleAsync();

        await _mediator.Received().Send(
            Arg.Is<DistributeDailyChallengeRolesCommand>(c => c!.Results.Count == 2),
            Arg.Any<CancellationToken>());
        _challenges.Received().AddLatestClubChallengeLinks(
            Arg.Is<IEnumerable<ClubChallengeLink>>(links => links!.Count() == 2));
        await _unitOfWork.Received().SaveChangesAsync(Arg.Any<CancellationToken>());
        _postedMessages.Should().Contain(m => m.Contains("The results are in!"))
            .And.Contain(m => m.Contains("Next challenges"));
        _adminNotices.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PostsThePodiumAndThePlacesBelowIt_ForEachDifficulty()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"), (Easy, 1, "old-easy"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("a", "b", "c", "d", "e"));

        await HandleAsync();

        var nl = Environment.NewLine;
        _postedMessages[0].Should().Be(
            $"# :trophy: The results are in! :trophy: \n## Hard{nl}" +
            $":first_place:nick-a (5000 points, 1000km){nl}" +
            $":second_place:nick-b (5000 points, 1000km){nl}" +
            $":third_place:nick-c (5000 points, 1000km){nl}" +
            $"4. nick-d (5000 points, 1000km){nl}" +
            "5. nick-e (5000 points, 1000km)");
        _postedMessages[1].Should().Be($"\n## Easy{nl}No one participated :frowning2: ");
    }

    [Fact]
    public async Task Handle_LinksEveryNewChallenge()
    {
        await HandleAsync();

        _postedMessages.Should().ContainSingle().Which.Should().Be(
            "# :dart: Next challenges :dart:" +
            "\n - [Hard (Hard map)](https://www.geoguessr.com/challenge/new-token)" +
            "\n - [Easy (Easy map)](https://www.geoguessr.com/challenge/new-token)");
    }

    [Fact]
    public async Task Handle_MarksTheDifficultyThatCouldNotBeCreated_InsteadOfLinkingNothing()
    {
        _client.CreateChallengeAsync(Arg.Is<PostChallengeRequestDto>(r => r.Map == MapIdOf(Hard)), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("boom"));

        await HandleAsync();

        _postedMessages.Should().ContainSingle().Which.Should().Be(
            "# :dart: Next challenges :dart:" +
            "\n - Hard: not available today" +
            "\n - [Easy (Easy map)](https://www.geoguessr.com/challenge/new-token)");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Handle_TreatsAChallengeWithoutAToken_AsNotCreated(string token)
    {
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .Returns(new PostChallengeResponseDto { Token = token });

        await HandleAsync();

        _postedMessages.Should().NotContain(m => m.Contains("geoguessr.com/challenge/"));
        _challenges.DidNotReceiveWithAnyArgs().AddLatestClubChallengeLinks(default!);
    }

    // ---- Phase 1 (reward) fails -------------------------------------------

    [Fact]
    public async Task Handle_StillCreatesAndPublishesTheNextChallenges_WhenTheHighscoresCannotBeRead()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        _challenges.Received().AddLatestClubChallengeLinks(
            Arg.Is<IEnumerable<ClubChallengeLink>>(links => links!.Count() == 2));
        _postedMessages.Should().Contain(m => m == "# Daily challenge results\nThe results of yesterday's challenges are not available.")
            .And.Contain(m => m.Contains("Next challenges"));
        _adminNotices.Should().ContainSingle().Which.Should().Be(
            ":warning: **Daily challenge: these steps failed**\n- reading the results of Hard: GeoGuessr is down");
    }

    [Fact]
    public async Task Handle_StillCreatesAndPublishesTheNextChallenges_WhenTheRolesCannotBeDistributed()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("player-1"));
        _mediator.Send(Arg.Any<DistributeDailyChallengeRolesCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Discord is down"));

        await HandleAsync();

        // The results were read, so they are published even though the roles could not be handed out.
        _postedMessages.Should().Contain(m => m.Contains("The results are in!"))
            .And.Contain(m => m.Contains("Next challenges"))
            .And.NotContain(m => m.Contains("not available"));
        _adminNotices.Should().ContainSingle()
            .Which.Should().Contain("handing out the podium roles: Discord is down");
        await _unitOfWork.Received().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_NamesTheDifficultyWhoseResultsAreMissing_BesideTheOthersResults()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"), (Easy, 1, "old-easy"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        _postedMessages.Should().HaveCount(3);
        _postedMessages[0].Should().StartWith("# :trophy: The results are in! :trophy: \n## Easy");
        _postedMessages[1].Should().Be("\n## Hard\nThe results are not available.");
        _postedMessages[2].Should().Contain("Next challenges");
    }

    // ---- Phase 2 (create) fails -------------------------------------------

    [Fact]
    public async Task Handle_StillPublishesTheResults_WhenNoChallengeCanBeCreated()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("player-1"));
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        await _mediator.Received().Send(Arg.Any<DistributeDailyChallengeRolesCommand>(), Arg.Any<CancellationToken>());
        _postedMessages.Should().Contain(m => m.Contains("The results are in!"))
            .And.Contain(NoChallenges + " Yesterday's challenges stay open.");
        _adminNotices.Should().ContainSingle().Which.Should().Be(
            ":warning: **Daily challenge: these steps failed**" +
            "\n- creating the new Hard challenge, creating the new Easy challenge: GeoGuessr is down",
            "a reason several steps share is told once");
    }

    [Fact]
    public async Task Handle_KeepsTheActiveChallenges_WhenNoChallengeCanBeCreated()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"), (Easy, 1, "old-easy"));
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        _challenges.DidNotReceive().AddLatestClubChallengeLinks(Arg.Any<IEnumerable<ClubChallengeLink>>());
        _challenges.DidNotReceive().DeleteLatestClubChallengeLinks(Arg.Any<IEnumerable<ClubChallengeLink>>());
    }

    [Fact]
    public async Task Handle_KeepsTheActiveChallengeOfTheDifficultyThatFailed_AndReplacesTheOthers()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"), (Easy, 1, "old-easy"));
        _client.CreateChallengeAsync(
                Arg.Is<PostChallengeRequestDto>(r => r!.Map == MapIdOf(Hard)), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        _challenges.Received().AddLatestClubChallengeLinks(
            Arg.Is<IEnumerable<ClubChallengeLink>>(links => links!.Single().Difficulty == Easy));
        _challenges.Received().DeleteLatestClubChallengeLinks(
            Arg.Is<IEnumerable<ClubChallengeLink>>(links => links!.Single().ChallengeId == "old-easy"));
        _postedMessages.Should().Contain(m => m.Contains("\n - Hard: not available today, yesterday's challenge stays open\n"));
    }

    [Fact]
    public async Task Handle_DoesNotAnnounceChallengesItCouldNotStore()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("player-1"));
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("the database is down"));

        await HandleAsync();

        _postedMessages.Should().Contain(m => m.Contains("The results are in!"))
            .And.Contain(NoChallenges + " Yesterday's challenges stay open.")
            .And.NotContain(m => m.Contains("geoguessr.com/challenge/"));
        _adminNotices.Should().ContainSingle()
            .Which.Should().Contain("storing the new challenges: the database is down");
    }

    [Fact]
    public async Task Handle_ReportsTheFailure_WhenTheConfigurationCannotBeRead()
    {
        File.Delete(_configFilePath);

        await HandleAsync();

        _postedMessages.Should().ContainSingle()
            .Which.Should().Be(NoChallenges, "there is no challenge of yesterday that could stay open");
        _adminNotices.Should().ContainSingle()
            .Which.Should().Contain("reading the challenge configuration file: ").And.Contain(_configFilePath);
    }

    [Fact]
    public async Task Handle_TellsTheAdmins_WhenTheConfigurationListsNoDifficulty()
    {
        WriteConfiguration();

        await HandleAsync();

        _postedMessages.Should().ContainSingle().Which.Should().Be(NoChallenges);
        _adminNotices.Should().ContainSingle()
            .Which.Should().Contain("creating the new challenges: The challenge configuration file lists no difficulty.");
    }

    // ---- Both phases fail -------------------------------------------------

    [Fact]
    public async Task Handle_PostsASingleFailureNotice_WhenNeitherPhaseDelivered()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        _postedMessages.Should().ContainSingle().Which.Should().Be(
            "# Daily challenge\nThere are no results and no new challenges today. Yesterday's challenges stay open.");
        _adminNotices.Should().ContainSingle()
            .Which.Should().Contain("reading the results of Hard, creating the new Hard challenge");
        _challenges.DidNotReceive().DeleteLatestClubChallengeLinks(Arg.Any<IEnumerable<ClubChallengeLink>>());
    }

    [Fact]
    public async Task Handle_StillPostsTheResults_WhenOnlyTheRolesAndTheNewChallengesFailed()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("player-1"));
        _mediator.Send(Arg.Any<DistributeDailyChallengeRolesCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Discord is down"));
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));

        await HandleAsync();

        _postedMessages.Should().HaveCount(2);
        _postedMessages[0].Should().Contain("nick-player-1");
        _postedMessages[1].Should().Be(NoChallenges + " Yesterday's challenges stay open.");
        _adminNotices.Should().ContainSingle();
    }

    // ---- The admins' notice -----------------------------------------------

    [Fact]
    public async Task Handle_StillPostsToTheMembers_WhenTheAdminNoticeCannotBeSent()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GeoGuessr is down"));
        _discord.SendMessageAsync(
                Arg.Any<string>(), AdminChannelId, Arg.Any<MessageMentions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("no such channel"));

        var act = async () => await HandleAsync();

        await act.Should().NotThrowAsync();
        _postedMessages.Should().HaveCount(2);
    }

    [Fact]
    public async Task Handle_TellsTheAdminsWhichPostFailed_WhenTheMembersChannelCannotBeReached()
    {
        _discord.SendMessageAsync(Arg.Any<string>(), TextChannelId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Missing Access"));

        await HandleAsync();

        _adminNotices.Should().ContainSingle()
            .Which.Should().Contain("posting the new challenges: Missing Access");
    }

    [Fact]
    public async Task Handle_TellsTheAdminsAndRethrows_WhenTheActiveChallengesCannotBeRead()
    {
        _challenges.ReadLatestClubChallengeLinksAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("the database is down"));

        var act = async () => await HandleAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
        _postedMessages.Should().BeEmpty();
        _adminNotices.Should().ContainSingle().Which.Should().Contain("the database is down");
    }

    [Fact]
    public async Task Handle_PutsTheReasonOnOneLine_WithItsInnerCause()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Saving\nfailed.", new TimeoutException("No reply.")));

        await HandleAsync();

        _adminNotices.Should().ContainSingle()
            .Which.Should().EndWith("\n- storing the new challenges: Saving failed. (No reply.)");
    }

    [Fact]
    public async Task Handle_KeepsTheAdminNoticeWithinOneDiscordMessage()
    {
        WriteConfiguration([.. Enumerable.Range(1, 30).Select(i => ($"Difficulty {i}", i))]);
        _client.CreateChallengeAsync(Arg.Any<PostChallengeRequestDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(call => new HttpRequestException(
                call.Arg<PostChallengeRequestDto>().Map + new string('x', 5000)));

        await HandleAsync();

        _adminNotices.Should().ContainSingle().Which.Length.Should().BeLessThanOrEqualTo(2000);
    }

    // ---- Phase 3 (publish) fails ------------------------------------------

    [Fact]
    public async Task Handle_StillAnnouncesTheNextChallenges_WhenPublishingTheResultsFails()
    {
        ArrangeActiveChallenges((Hard, 2, "old-hard"));
        _client.ReadHighscoresAsync("old-hard", Arg.Any<ReadHighscoresQueryParams>(), Arg.Any<CancellationToken>())
            .Returns(Highscores("player-1"));
        _discord.SendMessageAsync(Arg.Is<string>(m => m!.Contains("The results are in!")), TextChannelId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Discord is down"));

        await HandleAsync();

        _postedMessages.Should().Contain(m => m.Contains("Next challenges"));
    }

    [Fact]
    public async Task Handle_DoesNotThrow_WhenDiscordIsUnreachable()
    {
        _discord.SendMessageAsync(Arg.Any<string>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Discord is down"));

        var act = async () => await HandleAsync();

        await act.Should().NotThrowAsync("the challenges are already stored; the job has nothing left to retry");
        await _unitOfWork.Received().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- Helpers ----------------------------------------------------------

    private const string NoChallenges =
        "# :dart: Next challenges :dart:\nNo new challenges are available today.";

    private Task HandleAsync() =>
        new DailyChallengeHandler(
                _factory,
                _challenges,
                _discord,
                _mediator,
                _unitOfWork,
                NullLogger<DailyChallengeHandler>.Instance,
                Options.Create(new DailyChallengesConfiguration
                {
                    Schedule = "0 0 0 * * ?",
                    TextChannelId = TextChannelId,
                    ConfigurationFilePath = _configFilePath,
                    FirstRoleId = 100,
                    SecondRoleId = 200,
                    ThirdRoleId = 300,
                }),
                new GeoGuessrConfigurationBuilder().WithClub(MainClubId).BuildOptions(),
                Options.Create(new GeoGuessrAccountLinkingConfiguration
                {
                    AdminChannelId = AdminChannelId,
                    HasLinkedRoleId = 1,
                }))
            .Handle(new DailyChallengeCommand(), CancellationToken.None);

    private void ArrangeActiveChallenges(params (string Difficulty, int RolePriority, string ChallengeId)[] links) =>
        _challenges.ReadLatestClubChallengeLinksAsync(Arg.Any<CancellationToken>())
            .Returns(links.Select(l => ClubChallengeLink.Create(l.Difficulty, l.RolePriority, l.ChallengeId)).ToList());

    private static string MapIdOf(string difficulty) => $"map-{difficulty}";

    private void WriteConfiguration(params (string Difficulty, int RolePriority)[] difficulties)
    {
        var configuration = difficulties
            .Select(d => new ClubChallengeConfigurationDifficulty(d.Difficulty)
            {
                RolePriority = d.RolePriority,
                Entries =
                [
                    new ClubChallengeConfigurationDifficultyEntry(
                        Description: $"{d.Difficulty} map", MapId: MapIdOf(d.Difficulty), ForbidMoving: true,
                        ForbidRotating: false, ForbidZooming: false, TimeLimit: 60),
                ],
            })
            .ToList();

        File.WriteAllText(_configFilePath, JsonSerializer.Serialize(configuration));
    }

    private static ChallengeResultHighscoresDto Highscores(params string[] userIds) => new()
    {
        Items = userIds.Select(id => new ChallengeResultItemDto
        {
            Game = new ChallengeResultGameDto
            {
                Player = new ChallengeResultPlayerDto
                {
                    Id = id,
                    Nick = $"nick-{id}",
                    TotalScoreInPoints = 5000,
                    TotalDistance = new ChallengeResultPlayerDistanceDto
                    {
                        Meters = new ChallengeResultPlayerDistanceMetersDto { Amount = "1000", Unit = "km" },
                    },
                },
            },
        }).ToList(),
    };
}
