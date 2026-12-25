using Configuration;
using Entities;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.CountryChallenges;
using UseCases.UseCases.CountryChallenges.Configuration;
using Utilities;
using Xunit;
using static GeoClubBot.Tests.TestBuilders.CountryChallengeFiles;

namespace GeoClubBot.Tests.Application.UseCases.CountryChallenges;

/// <summary>What an admin is asked about before challenges are closed or an import is replaced (#657).</summary>
public sealed class CountryChallengeConfirmationQueriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 17, 0, 0, TimeSpan.Zero);

    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly ICountryChallengeRepository _repository = Substitute.For<ICountryChallengeRepository>();

    [Fact]
    public async Task Pending_NamesEveryChallengeWaitingForItsResults()
    {
        _repository.ReadPendingPostsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            CountryChallengePost.Create("Mongolia Monday", new DateOnly(2026, 12, 21), "Mongolia", "mn", "map", null, 60,
                false, false, false, "token", 1, Now, new DateOnly(2026, 12, 22))
        ]);

        var result = await Handler().Handle(new ReadPendingCountryChallengesQuery(), CancellationToken.None);

        result.Value.Should().Equal("Mongolia Monday: Mongolia (2026-12-21)");
    }

    [Fact]
    public async Task Pending_IsRefused_WhileTheFeatureIsOff() =>
        (await Handler(enabled: false).Handle(new ReadPendingCountryChallengesQuery(), CancellationToken.None))
            .Error.Code.Should().Be(RunCountryChallengesHandler.DisabledCode);

    [Fact]
    public async Task Imported_CountsOnlyTheImportOfTheCurrentSeason()
    {
        var plan = Plan(File(Fixed("Mongolia Monday", DayOfWeek.Monday, Country("Mongolia"))) with
        {
            Leaderboard = new LeaderboardSection { Season = "Season 3" }
        });
        _mediator.Send(Arg.Any<LoadCountryChallengePlanQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<CountryChallengePlan>.Success(plan));
        _repository.ReadAwardsAsync("Season 3", Arg.Any<CancellationToken>()).Returns(
        [
            CountryChallengePointAward.Imported("Season 3", "a", "Ann", 12, Now),
            CountryChallengePointAward.Imported("Season 3", "b", "Bob", 7, Now),
            CountryChallengePointAward.ForPlacement("Season 3", 1, 1, "a", "Ann", 5, Now)
        ]);

        var result = await Handler().Handle(new ReadImportedCountryChallengeStandingsQuery(), CancellationToken.None);

        result.Value.Should().Be(new ImportedCountryChallengeStandings("Season 3", 2, 19));
    }

    private CountryChallengeConfirmationQueriesHandler Handler(bool enabled = true) => new(
        _mediator, _repository, Options.Create(new CountryChallengesConfiguration { Enabled = enabled, Schedule = "0 0 17 ? * * *" }));
}
