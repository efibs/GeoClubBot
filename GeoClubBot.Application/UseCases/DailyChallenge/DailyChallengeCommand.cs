using System.Text;
using System.Text.Json;
using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.OutputPorts.GeoGuessr.Assemblers;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.DailyChallenge;

public sealed record DailyChallengeCommand : ICommand;

/// <summary>
/// Runs the daily challenge in three phases: reward the players of the challenges that just ended,
/// create the challenges for the next round, and publish both to Discord. The phases are isolated
/// from each other, so a GeoGuessr or Discord hiccup in one of them cannot take the others down:
/// publishing always runs, and tells the members in plain words what is not available today. What failed
/// and why goes to the admins, in one notice at the end of the run.
/// </summary>
public sealed partial class DailyChallengeHandler(
    IGeoGuessrClientFactory geoGuessrClientFactory,
    IClubChallengeRepository clubChallenges,
    IDiscordMessageAccess discordMessageAccess,
    ISender mediator,
    IUnitOfWork unitOfWork,
    ILogger<DailyChallengeHandler> logger,
    IOptions<DailyChallengesConfiguration> config,
    IOptions<GeoGuessrConfiguration> geoGuessrConfig,
    IOptions<GeoGuessrAccountLinkingConfiguration> accountLinkingConfig) : IRequestHandler<DailyChallengeCommand, Unit>
{
    private const string NextChallengesTitle = "# :dart: Next challenges :dart:";

    private const string NoResultsAndNoChallengesMessage =
        "# Daily challenge\n" +
        "There are no results and no new challenges today. Yesterday's challenges stay open.";

    private const string NoResultsMessage =
        "# Daily challenge results\nThe results of yesterday's challenges are not available.";

    private const string NoChallengesMessage =
        NextChallengesTitle + "\nNo new challenges are available today.";

    private const string YesterdaysStayOpen = " Yesterday's challenges stay open.";

    private static readonly Random Rng = new();

    // Challenges are always created on behalf of the main club's account.
    private IGeoGuessrClient GeoGuessrClient =>
        _geoGuessrClient ??= geoGuessrClientFactory.CreateClient(geoGuessrConfig.Value.MainClub.ClubId);
    private IGeoGuessrClient? _geoGuessrClient;

    public async Task<Unit> Handle(DailyChallengeCommand request, CancellationToken cancellationToken)
    {
        var failures = new List<DailyChallengeFailure>();

        // Reading the active challenges is the one step without a fallback: a database that cannot
        // be read has nothing to reward, nothing to replace and nowhere to store the next round.
        List<ClubChallengeLink> activeLinks;
        try
        {
            activeLinks = await clubChallenges.ReadLatestClubChallengeLinksAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failures.Add(DailyChallengeFailure.Of("reading the active challenges (nothing else was run)", ex));
            await TellAdminsAsync(failures, cancellationToken).ConfigureAwait(false);
            throw;
        }

        var previous = await RewardPreviousChallengesAsync(activeLinks, failures, cancellationToken).ConfigureAwait(false);
        var next = await CreateNextChallengesAsync(activeLinks, failures, cancellationToken).ConfigureAwait(false);

        await PublishAsync(activeLinks, previous, next, failures, cancellationToken).ConfigureAwait(false);

        // Last, so that it can name a message that could not be posted, and never delays the members' posts.
        await TellAdminsAsync(failures, cancellationToken).ConfigureAwait(false);

        return Unit.Value;
    }

    /// <summary>
    /// The outcome of phase 1: the results it read, and the difficulties whose results it could not read.
    /// </summary>
    private sealed record PreviousChallenges(List<ClubChallengeResult> Results, List<string> MissingDifficulties);

    /// <summary>The outcome of phase 2. When it faulted, no challenge was stored and the active ones stay.</summary>
    private sealed record NextChallenges(List<ClubChallenge> Challenges, bool Faulted);

    /// <summary>
    /// Phase 1: read the leaderboards of the challenges that just ended and hand out the podium
    /// roles. A leaderboard that cannot be read only costs that one difficulty its rewards.
    /// </summary>
    private async Task<PreviousChallenges> RewardPreviousChallengesAsync(
        List<ClubChallengeLink> activeLinks,
        List<DailyChallengeFailure> failures,
        CancellationToken cancellationToken)
    {
        var results = new List<ClubChallengeResult>(activeLinks.Count);
        var missingDifficulties = new List<string>();

        foreach (var link in activeLinks)
        {
            try
            {
                var queryParams = new ReadHighscoresQueryParams { Limit = 10, MinRounds = 5 };
                var response = await GeoGuessrClient
                    .ReadHighscoresAsync(link.ChallengeId, queryParams, cancellationToken)
                    .ConfigureAwait(false);

                results.Add(new ClubChallengeResult(
                    link.Difficulty,
                    link.RolePriority,
                    ChallengeResultHighScoresAssembler.AssembleEntities(response)));
            }
            catch (Exception ex)
            {
                LogHighscoresFailed(logger, ex, link.Difficulty, link.ChallengeId);
                failures.Add(DailyChallengeFailure.Of($"reading the results of {link.Difficulty}", ex));
                missingDifficulties.Add(link.Difficulty);
            }
        }

        try
        {
            await mediator
                .Send(new DistributeDailyChallengeRolesCommand(results), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The roles are a reward, not the announcement: the players still get to read the
            // results in Discord even when Discord refused the role update.
            LogRoleDistributionFailed(logger, ex);
            failures.Add(DailyChallengeFailure.Of("handing out the podium roles", ex));
        }

        return new PreviousChallenges(results, missingDifficulties);
    }

    /// <summary>
    /// Phase 2: create one challenge per configured difficulty and make it the active one. A
    /// difficulty whose challenge could not be created keeps the challenge it already has, so its
    /// players are rewarded on the next run instead of being dropped.
    /// </summary>
    private async Task<NextChallenges> CreateNextChallengesAsync(
        List<ClubChallengeLink> activeLinks,
        List<DailyChallengeFailure> failures,
        CancellationToken cancellationToken)
    {
        List<ClubChallengeConfigurationDifficulty> challengeConfig;
        try
        {
            challengeConfig = await ReadConfigurationAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogConfigurationUnreadable(logger, ex, config.Value.ConfigurationFilePath);
            failures.Add(DailyChallengeFailure.Of("reading the challenge configuration file", ex));
            return new NextChallenges([], Faulted: true);
        }

        if (challengeConfig.Count == 0)
        {
            failures.Add(new DailyChallengeFailure(
                "creating the new challenges", "The challenge configuration file lists no difficulty."));
            return new NextChallenges([], Faulted: true);
        }

        var challenges = new List<ClubChallenge>(challengeConfig.Count);
        var newLinks = new List<ClubChallengeLink>(challengeConfig.Count);
        var keptDifficulties = new HashSet<string>(StringComparer.Ordinal);

        foreach (var difficulty in challengeConfig)
        {
            var (challenge, link) = await CreateChallengeAsync(difficulty, failures, cancellationToken)
                .ConfigureAwait(false);
            challenges.Add(challenge);

            if (link is null)
            {
                keptDifficulties.Add(difficulty.Difficulty);
            }
            else
            {
                newLinks.Add(link);
            }
        }

        if (newLinks.Count == 0)
        {
            // Nothing to swap in — leave the active challenges alone so the next run can retry them.
            return new NextChallenges(challenges, Faulted: true);
        }

        clubChallenges.AddLatestClubChallengeLinks(newLinks);
        clubChallenges.DeleteLatestClubChallengeLinks(
            activeLinks.Where(l => !keptDifficulties.Contains(l.Difficulty)));

        try
        {
            // Commit before announcing: a challenge the players are told about but that was never
            // stored is played without anyone ever being rewarded for it.
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogChallengesNotStored(logger, ex);
            failures.Add(DailyChallengeFailure.Of("storing the new challenges", ex));
            return new NextChallenges(challenges, Faulted: true);
        }

        return new NextChallenges(challenges, Faulted: false);
    }

    /// <summary>
    /// Phase 3: always runs. Publishes whatever the phases above produced, and tells the members which
    /// part is not available, in a single message if that is all of it.
    /// </summary>
    private async Task PublishAsync(
        List<ClubChallengeLink> activeLinks,
        PreviousChallenges previous,
        NextChallenges next,
        List<DailyChallengeFailure> failures,
        CancellationToken cancellationToken)
    {
        var noResultsReadable = previous.Results.Count == 0 && previous.MissingDifficulties.Count > 0;

        if (noResultsReadable && next.Faulted)
        {
            await TryPublishAsync(
                    "posting that nothing is available today",
                    () => SendMessageAsync(NoResultsAndNoChallengesMessage, cancellationToken),
                    failures)
                .ConfigureAwait(false);
            return;
        }

        // Two separate attempts: failing to publish the results must not cost the players the
        // announcement of the challenges they are supposed to play today.
        await TryPublishAsync(
            "posting the results",
            async () =>
            {
                if (noResultsReadable)
                {
                    await SendMessageAsync(NoResultsMessage, cancellationToken).ConfigureAwait(false);
                }
                else if (previous.Results.Count > 0)
                {
                    await SendLastChallengeResultsAsync(previous, cancellationToken).ConfigureAwait(false);
                }
            },
            failures).ConfigureAwait(false);

        await TryPublishAsync(
            "posting the new challenges",
            async () =>
            {
                // Only challenges that are stored may be announced; a faulted phase 2 stored none, so
                // the players are told that the challenges they already have stay open instead.
                if (next.Faulted)
                {
                    var message = activeLinks.Count > 0 ? NoChallengesMessage + YesterdaysStayOpen : NoChallengesMessage;
                    await SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await SendNextChallengesAsync(next.Challenges, activeLinks, cancellationToken).ConfigureAwait(false);
                }
            },
            failures).ConfigureAwait(false);
    }

    private async Task TryPublishAsync(string step, Func<Task> publish, List<DailyChallengeFailure> failures)
    {
        try
        {
            await publish().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogPublishFailed(logger, ex);
            failures.Add(DailyChallengeFailure.Of(step, ex));
        }
    }

    private async Task TellAdminsAsync(List<DailyChallengeFailure> failures, CancellationToken cancellationToken)
    {
        if (failures.Count == 0)
        {
            return;
        }

        try
        {
            await discordMessageAccess
                .SendMessageAsync(
                    DailyChallengeFailureNotice.Render(failures),
                    accountLinkingConfig.Value.AdminChannelId,
                    MessageMentions.None,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogAdminNoticeFailed(logger, ex);
        }
    }

    private async Task<List<ClubChallengeConfigurationDifficulty>> ReadConfigurationAsync(CancellationToken cancellationToken)
    {
        var configFileString = await File
            .ReadAllTextAsync(config.Value.ConfigurationFilePath, cancellationToken)
            .ConfigureAwait(false);

        return JsonSerializer.Deserialize<List<ClubChallengeConfigurationDifficulty>>(configFileString)
               ?? throw new InvalidOperationException(
                   $"Invalid challenge configuration file: {config.Value.ConfigurationFilePath}");
    }

    /// <summary>
    /// Creates the challenge for one difficulty. Returns a challenge without a link when GeoGuessr
    /// could not create it, which publishes as not available and keeps the current challenge alive.
    /// </summary>
    private async Task<(ClubChallenge Challenge, ClubChallengeLink? Link)> CreateChallengeAsync(
        ClubChallengeConfigurationDifficulty difficulty,
        List<DailyChallengeFailure> failures,
        CancellationToken cancellationToken)
    {
        try
        {
            var entry = difficulty.Entries[Rng.Next(0, difficulty.Entries.Count)];
            var apiRequest = new PostChallengeRequestDto
            {
                AccessLevel = 1,
                ChallengeType = 0,
                ForbidMoving = entry.ForbidMoving,
                ForbidRotating = entry.ForbidRotating,
                ForbidZooming = entry.ForbidZooming,
                Map = entry.MapId,
                TimeLimit = entry.TimeLimit
            };

            var response = await GeoGuessrClient.CreateChallengeAsync(apiRequest, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(response.Token))
            {
                // A challenge without a token cannot be played or linked; treat it like a failure.
                throw new InvalidOperationException("GeoGuessr returned a challenge without a token.");
            }

            return (
                new ClubChallenge(difficulty.Difficulty, difficulty.RolePriority, entry.Description, response.Token),
                ClubChallengeLink.Create(difficulty.Difficulty, difficulty.RolePriority, response.Token));
        }
        catch (Exception ex)
        {
            LogChallengeCreationFailed(logger, ex, difficulty.Difficulty);
            failures.Add(DailyChallengeFailure.Of($"creating the new {difficulty.Difficulty} challenge", ex));
            return (new ClubChallenge(difficulty.Difficulty, difficulty.RolePriority, string.Empty, string.Empty), null);
        }
    }

    private Task SendMessageAsync(string message, CancellationToken cancellationToken) =>
        discordMessageAccess.SendMessageAsync(message, config.Value.TextChannelId, cancellationToken);

    private async Task SendLastChallengeResultsAsync(PreviousChallenges previous, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder("# :trophy: The results are in! :trophy: ");

        foreach (var lastChallengeResult in previous.Results)
        {
            builder.Append("\n## ");
            builder.Append(lastChallengeResult.Difficulty);

            if (!lastChallengeResult.Players.Any())
            {
                builder.AppendLine();
                builder.Append("No one participated :frowning2: ");
            }
            else
            {
                AppendPlayers(builder, lastChallengeResult.Players);
            }

            await SendMessageAsync(builder.ToString(), cancellationToken).ConfigureAwait(false);

            builder = new StringBuilder();
        }

        foreach (var difficulty in previous.MissingDifficulties)
        {
            await SendMessageAsync($"\n## {difficulty}\nThe results are not available.", cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static void AppendPlayers(StringBuilder builder, List<ClubChallengeResultPlayer> players)
    {
        var place = 1;
        foreach (var player in players)
        {
            builder.AppendLine();
            switch (place)
            {
                case 1: builder.Append(":first_place:"); break;
                case 2: builder.Append(":second_place:"); break;
                case 3: builder.Append(":third_place:"); break;
                default:
                    builder.Append(place);
                    builder.Append(". ");
                    break;
            }

            builder.Append(player.Nickname);
            builder.Append(" (");
            builder.Append(player.TotalScore);
            builder.Append(", ");
            builder.Append(player.TotalDistance);
            builder.Append(')');

            place++;
        }
    }

    private async Task SendNextChallengesAsync(
        List<ClubChallenge> nextChallenges,
        List<ClubChallengeLink> activeLinks,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder(NextChallengesTitle);

        foreach (var nextChallenge in nextChallenges)
        {
            if (nextChallenge.ChallengeId == string.Empty)
            {
                builder.Append("\n - ");
                builder.Append(nextChallenge.Difficulty);
                builder.Append(": not available today");
                if (activeLinks.Any(l => l.Difficulty == nextChallenge.Difficulty))
                {
                    builder.Append(", yesterday's challenge stays open");
                }

                continue;
            }

            builder.Append("\n - [");
            builder.Append(nextChallenge.Difficulty);
            builder.Append(" (");
            builder.Append(nextChallenge.Description);
            builder.Append(")](https://www.geoguessr.com/challenge/");
            builder.Append(nextChallenge.ChallengeId);
            builder.Append(")");
        }

        await SendMessageAsync(builder.ToString(), cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(LogLevel.Error, "Could not read the highscores of the '{difficulty}' challenge '{challengeId}'.")]
    static partial void LogHighscoresFailed(
        ILogger<DailyChallengeHandler> logger,
        Exception exception,
        string difficulty,
        string challengeId);

    [LoggerMessage(LogLevel.Error, "Could not distribute the daily challenge roles.")]
    static partial void LogRoleDistributionFailed(ILogger<DailyChallengeHandler> logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Could not read the challenge configuration file '{configurationFilePath}'.")]
    static partial void LogConfigurationUnreadable(
        ILogger<DailyChallengeHandler> logger,
        Exception exception,
        string configurationFilePath);

    [LoggerMessage(LogLevel.Error, "Could not create the next '{difficulty}' challenge.")]
    static partial void LogChallengeCreationFailed(
        ILogger<DailyChallengeHandler> logger,
        Exception exception,
        string difficulty);

    [LoggerMessage(LogLevel.Error, "Could not store the new daily challenges; they will not be announced.")]
    static partial void LogChallengesNotStored(ILogger<DailyChallengeHandler> logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Could not publish the daily challenge message.")]
    static partial void LogPublishFailed(ILogger<DailyChallengeHandler> logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Could not tell the admins that part of the daily challenge failed.")]
    static partial void LogAdminNoticeFailed(ILogger<DailyChallengeHandler> logger, Exception exception);
}
