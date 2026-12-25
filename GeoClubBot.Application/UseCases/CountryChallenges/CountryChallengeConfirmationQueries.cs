using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.CountryChallenges;

/// <summary>
/// The challenges <see cref="EvaluateCountryChallengesNowCommand"/> would close now, labelled as its report
/// labels them, to ask before it does (#657).
/// </summary>
public sealed record ReadPendingCountryChallengesQuery : IQuery<Result<IReadOnlyList<string>>>;

/// <summary>
/// The import <see cref="ImportCountryChallengeStandingsCommand"/> would replace, to ask before it does (#657).
/// </summary>
public sealed record ReadImportedCountryChallengeStandingsQuery : IQuery<Result<ImportedCountryChallengeStandings>>;

/// <param name="PlayerCount">0 when nothing was imported into the season yet.</param>
public sealed record ImportedCountryChallengeStandings(string Season, int PlayerCount, int TotalPoints);

public sealed class CountryChallengeConfirmationQueriesHandler(
    ISender mediator,
    ICountryChallengeRepository repository,
    IOptions<CountryChallengesConfiguration> options)
    : IRequestHandler<ReadPendingCountryChallengesQuery, Result<IReadOnlyList<string>>>,
      IRequestHandler<ReadImportedCountryChallengeStandingsQuery, Result<ImportedCountryChallengeStandings>>
{
    public async Task<Result<IReadOnlyList<string>>> Handle(
        ReadPendingCountryChallengesQuery request, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return Error.Validation(RunCountryChallengesHandler.DisabledCode, RunCountryChallengesHandler.DisabledMessage);
        }

        var pending = await repository.ReadPendingPostsAsync(cancellationToken).ConfigureAwait(false);
        return Result<IReadOnlyList<string>>.Success([.. pending.Select(EvaluateCountryChallengesHandler.Label)]);
    }

    public async Task<Result<ImportedCountryChallengeStandings>> Handle(
        ReadImportedCountryChallengeStandingsQuery request, CancellationToken cancellationToken)
    {
        var plan = await mediator.Send(new LoadCountryChallengePlanQuery(), cancellationToken).ConfigureAwait(false);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        var season = plan.Value.Leaderboard.Season;
        var imported = (await repository.ReadAwardsAsync(season, cancellationToken).ConfigureAwait(false))
            .Where(award => award.Source == CountryChallengePointSource.Import)
            .ToList();

        return new ImportedCountryChallengeStandings(season, imported.Count, imported.Sum(award => award.Points));
    }
}
