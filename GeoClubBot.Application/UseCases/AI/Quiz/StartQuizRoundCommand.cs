using System.Globalization;
using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Retrieval;
using UseCases.UseCases.AI.Tools;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>Draws a quiz question for a channel and records it as a round, before it is posted (#491).</summary>
/// <param name="Country">A country to draw from, as the member wrote it; null draws from every country.</param>
/// <param name="LesserKnownOnly">Leave out PlonkIt's pictures and the clues PlonkIt has a tip like.</param>
/// <param name="Difficulty">The difficulty asked for; null draws easy and medium questions.</param>
/// <param name="ExcludedChunkIds">Pictures not to draw: a series' earlier questions (#576).</param>
public sealed record StartQuizRoundCommand(
    ulong ChannelId,
    ulong UserId,
    string? Country = null,
    bool LesserKnownOnly = false,
    AiQuizDifficulty? Difficulty = null,
    AiQuizTopic? Topic = null,
    IReadOnlySet<Guid>? ExcludedChunkIds = null,
    bool WhichOne = false) : ICommand<Result<AiQuizRound>>;

public static class QuizErrorCodes
{
    public const string Disabled = "ai.quiz_disabled";
    public const string UnknownCountry = "ai.quiz_unknown_country";
    public const string NotReady = "ai.quiz_not_ready";
    public const string RoundNotFound = "ai.quiz_round_not_found";
    public const string AlreadyGuessed = "ai.quiz_already_guessed";
    public const string AlreadyRevealed = "ai.quiz_already_revealed";
    public const string NotYoursToReveal = "ai.quiz_not_yours_to_reveal";
    public const string AlreadyReported = "ai.quiz_already_reported";
    public const string SeriesRunning = "ai.quiz_series_running";
    public const string SeriesNotFound = "ai.quiz_series_not_found";
    public const string NotYourStats = "ai.quiz_not_your_stats";
    public const string NotYoursToStop = "ai.quiz_not_yours_to_stop";
}

/// <summary>
/// Picks a rated picture that makes the question wanted. With no country chosen, whatever the picture's
/// clue tells (#538): "Which country is this?" of a picture whose guide tells the country, "Where in
/// Japan?" of one whose guide places it in part of the country, drawn together. With a country, "Where in
/// X?", else "What here is typical of X?" — asking which country a member has just named is no question.
/// Pictures never asked come first. When no rated picture fits, a few drawn from the index are rated while
/// the member waits, from the day's whole allowance.
/// </summary>
public sealed partial class StartQuizRoundHandler(
    IKnowledgeIndex knowledgeIndex,
    IAiQuizItemRepository items,
    IAiQuizRoundRepository rounds,
    IAiQuizReportRepository reports,
    QuizPictureRater rater,
    QuizPictureDraw pictureDraw,
    MainGuideOverlap mainGuide,
    KnowledgeCountryDirectory countryDirectory,
    QuizLookAlikeQuestion lookAlikes,
    IOptions<AiQuizConfiguration> configuration,
    IOptions<AiConfiguration> aiConfiguration,
    TimeProvider timeProvider,
    ILogger<StartQuizRoundHandler> logger)
    : IRequestHandler<StartQuizRoundCommand, Result<AiQuizRound>>
{
    /// <summary>Rated pictures read per kind asked; a few may be gone from the index or changed since.</summary>
    private const int CandidatesPerDraw = 8;

    /// <summary>Draws per kind while those before held only photos with a map set over their edge (#625), which leave the pool.</summary>
    private const int MaxDrawsPerKind = 5;

    /// <summary>The longest explanation stored; the reveal cuts it shorter.</summary>
    private const int MaxExplanationLength = 1_000;

    public async Task<Result<AiQuizRound>> Handle(StartQuizRoundCommand request, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;
        if (!aiConfiguration.Value.Active || !settings.Enabled)
        {
            return Error.Validation(QuizErrorCodes.Disabled, "The quiz is turned off.");
        }

        IReadOnlyList<string>? spellings = null;
        string? countryName = null;
        if (!string.IsNullOrWhiteSpace(request.Country))
        {
            var gazetteer = await countryDirectory.ReadAsync(cancellationToken).ConfigureAwait(false);
            var resolved = ResolveCountry(gazetteer, request.Country);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            (spellings, countryName) = resolved.Value;
        }

        // "Which one is from X?" (#580): built from a rated picture and its look-alikes, never rated itself.
        if (request.WhichOne)
        {
            if (await lookAlikes.BuildAsync(request, spellings, settings, cancellationToken).ConfigureAwait(false) is not { } built)
            {
                LogNotReady(logger, request.Country ?? "any country", "which one", request.Topic?.ToString() ?? "any topic", request.LesserKnownOnly);
                return Error.NotFound(QuizErrorCodes.NotReady,
                    "No \"which one\" question could be put together just now: it needs four look-alike pictures and a model to check them. Try again later, or without the option.");
            }

            rounds.Add(built);
            return built;
        }

        var wanted = new QuizWanted(
            spellings is null
                ? [[AiQuizQuestionKind.Country, AiQuizQuestionKind.Region]]
                : [[AiQuizQuestionKind.Region], [AiQuizQuestionKind.Clue]],
            request.Difficulty is { } difficulty ? [difficulty] : [AiQuizDifficulty.Easy, AiQuizDifficulty.Medium],
            request.Topic,
            request.ExcludedChunkIds ?? new HashSet<Guid>());
        var excluded = request.LesserKnownOnly ? MainGuideOverlap.MainGuide : null;

        var picked = await DrawRatedAsync(wanted, spellings, excluded, request.LesserKnownOnly, cancellationToken).ConfigureAwait(false)
                     ?? await RateOnTheSpotAsync(wanted, spellings, excluded, request.LesserKnownOnly, cancellationToken).ConfigureAwait(false);

        if (picked is not { } pick)
        {
            LogNotReady(logger, request.Country ?? "any country", request.Difficulty?.ToString() ?? "easy or medium",
                request.Topic?.ToString() ?? "any topic", request.LesserKnownOnly);
            return Error.NotFound(QuizErrorCodes.NotReady,
                "No picture is ready for that choice yet. Pictures are rated for the quiz every night, so try again later"
                + (request.Difficulty is null && request.Country is null && !request.LesserKnownOnly && request.Topic is null ? "." : ", or with fewer filters."));
        }

        var round = ToRound(pick.Hit, pick.Question, countryName, request, settings, timeProvider.GetUtcNow());
        rounds.Add(round);
        LogStarted(logger, pick.Hit.SourceUrl, round.Kind, round.Difficulty, request.Country ?? "any country");
        return round;
    }

    /// <summary>The first rated picture that fits, groups of kinds in the order wanted; null when none does.</summary>
    private async Task<(KnowledgeHit Hit, AiQuizItemQuestion Question)?> DrawRatedAsync(
        QuizWanted wanted,
        IReadOnlyList<string>? spellings,
        string? excluded,
        bool lesserKnownOnly,
        CancellationToken cancellationToken)
    {
        foreach (var kinds in wanted.KindGroups)
        {
            for (var draws = 0; draws < MaxDrawsPerKind; draws++)
            {
                var (picked, foundInsetMaps) = await DrawRatedAsync(wanted, kinds, spellings, excluded, lesserKnownOnly, cancellationToken).ConfigureAwait(false);
                if (picked is not null)
                {
                    return picked;
                }

                if (!foundInsetMaps)
                {
                    break;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// One draw of rated pictures for one group of kinds. A photo with a map set over its edge loses its
    /// country and regional questions for good (#625): it was rated before the bot looked for such maps.
    /// </summary>
    private async Task<((KnowledgeHit Hit, AiQuizItemQuestion Question)? Picked, bool FoundInsetMaps)> DrawRatedAsync(
        QuizWanted wanted,
        IReadOnlyList<AiQuizQuestionKind> kinds,
        IReadOnlyList<string>? spellings,
        string? excluded,
        bool lesserKnownOnly,
        CancellationToken cancellationToken)
    {
        var drawn = await items.DrawAsync(
                new QuizItemDraw(kinds, wanted.Difficulties, rater.Version, spellings?.ToList(), excluded, wanted.Topic,
                    wanted.ExcludedChunkIds.Count > 0 ? [.. wanted.ExcludedChunkIds] : null),
                CandidatesPerDraw,
                cancellationToken)
            .ConfigureAwait(false);
        if (drawn.Count == 0)
        {
            return (null, false);
        }

        var hits = await knowledgeIndex.ReadChunksAsync([.. drawn.Select(item => item.ChunkId)], cancellationToken).ConfigureAwait(false);
        var byId = hits.ToDictionary(hit => hit.Id);

        // A picture gone from the index, or re-indexed with other words, is forgotten: the nightly run rates it anew.
        var stale = drawn
            .Where(item => !byId.TryGetValue(item.ChunkId, out var hit) || QuizPictureRater.ContentHashOf(hit) != item.ContentHash)
            .Select(item => item.ChunkId)
            .ToList();
        if (stale.Count > 0)
        {
            await items.RemoveAsync(stale, cancellationToken).ConfigureAwait(false);
        }

        var fresh = drawn.Where(item => !stale.Contains(item.ChunkId)).Select(item => byId[item.ChunkId]).ToList();
        fresh = await KeepLesserKnownAsync(fresh, lesserKnownOnly, cancellationToken).ConfigureAwait(false);

        // The draw leaves out pictures whose every question is retired; one of a picture's questions may still be (#582).
        var retired = await reports.ReadRetiredAsync([.. drawn.Select(item => item.ChunkId)], cancellationToken).ConfigureAwait(false);
        (KnowledgeHit, AiQuizItemQuestion)? picked = null;
        var withInsetMap = new List<Guid>();
        foreach (var item in drawn)
        {
            var hit = fresh.FirstOrDefault(candidate => candidate.Id == item.ChunkId);
            if (hit is null || wanted.QuestionOf(item, kinds, retired) is not { } question)
            {
                continue;
            }

            if (QuizRatingPrompt.ToldByAnInsetMap.Contains(question.Kind)
                && await rater.HasInsetMapAsync(hit, cancellationToken).ConfigureAwait(false))
            {
                withInsetMap.Add(item.ChunkId);
                continue;
            }

            picked = (hit, question);
            break;
        }

        if (withInsetMap.Count > 0)
        {
            LogInsetMaps(logger, withInsetMap.Count);
            await items.WithholdAsync(withInsetMap, QuizRatingPrompt.ToldByAnInsetMap, QuizRatingPrompt.InsetMapReason, cancellationToken)
                .ConfigureAwait(false);
        }

        return (picked, withInsetMap.Count > 0);
    }

    /// <summary>
    /// Rates a few unrated pictures drawn from the index, and asks the first that fits. Each rating is kept
    /// whether or not it fits, so no request is spent twice on one picture.
    /// </summary>
    private async Task<(KnowledgeHit Hit, AiQuizItemQuestion Question)?> RateOnTheSpotAsync(
        QuizWanted wanted,
        IReadOnlyList<string>? spellings,
        string? excluded,
        bool lesserKnownOnly,
        CancellationToken cancellationToken)
    {
        var attempts = configuration.Value.OnTheSpotRatings;
        if (attempts <= 0)
        {
            return null;
        }

        // A few more than will be rated, each from another country, since a lesser-known quiz leaves some out.
        var candidates = (await pictureDraw.DrawUnratedAsync(attempts * 3, spellings, excluded, attempts * 6, cancellationToken).ConfigureAwait(false)).ToList();
        candidates = await KeepLesserKnownAsync(
                [.. candidates.Where(candidate => !wanted.ExcludedChunkIds.Contains(candidate.Id))], lesserKnownOnly, cancellationToken)
            .ConfigureAwait(false);

        // A photo with a map set over its edge makes a clue question at most (#625): no request for one when none is wanted.
        if (!wanted.KindGroups.Any(kinds => kinds.Contains(AiQuizQuestionKind.Clue)))
        {
            foreach (var candidate in candidates.ToList())
            {
                if (await rater.HasInsetMapAsync(candidate, cancellationToken).ConfigureAwait(false))
                {
                    candidates.Remove(candidate);
                }
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var chain = await rater.ReadChainAsync(cancellationToken).ConfigureAwait(false);
        foreach (var picture in candidates.Take(attempts))
        {
            if (chain.Count == 0 || !await rater.TryReserveAsync(100, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            var outcome = await rater.RateAsync(picture, chain, cancellationToken).ConfigureAwait(false);
            if (outcome.Kind == QuizRatingOutcomeKind.RateLimited)
            {
                return null;
            }

            if (outcome.Kind == QuizRatingOutcomeKind.Failed)
            {
                chain = await rater.ReadChainAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (outcome.Item is { } item)
            {
                // Rated again after a version change, a picture keeps the questions retired before (#582).
                var retired = await reports.ReadRetiredAsync([item.ChunkId], cancellationToken).ConfigureAwait(false);
                foreach (var kinds in wanted.KindGroups)
                {
                    if (wanted.QuestionOf(item, kinds, retired) is { } question)
                    {
                        return (picture, question);
                    }
                }
            }
        }

        return null;
    }

    private async Task<List<KnowledgeHit>> KeepLesserKnownAsync(List<KnowledgeHit> hits, bool lesserKnownOnly, CancellationToken cancellationToken)
    {
        if (!lesserKnownOnly || hits.Count == 0)
        {
            return hits;
        }

        var marked = await mainGuide.MarkAsync(hits, cancellationToken).ConfigureAwait(false);
        var told = marked.Where(hit => hit.AlsoInMainGuide).Select(hit => hit.Id).ToHashSet();
        return [.. hits.Where(hit => !told.Contains(hit.Id))];
    }

    /// <summary>The round as posted: the options shuffled, the guide's words kept for the answer.</summary>
    internal static AiQuizRound ToRound(
        KnowledgeHit hit,
        AiQuizItemQuestion question,
        string? askedCountryName,
        StartQuizRoundCommand request,
        AiQuizConfiguration settings,
        DateTimeOffset nowUtc)
    {
        var options = question.Decoys.Take(AiQuizRound.OptionCount - 1).Append(question.Answer).ToArray();
        Random.Shared.Shuffle(options);

        var (guide, section, explanation) = GuideOf(hit);

        // "Where in Mongolia…": the country the question is within, the picture's own for a regional or
        // clue question even when the member spelt it otherwise.
        var countryName = question.Kind == AiQuizQuestionKind.Country
            ? null
            : QuizPictureRater.CountryCodeOf(hit) is { } code ? IsoCountries.NameOf(code) : askedCountryName;

        return AiQuizRound.Create(
            hit.Id,
            question.Kind,
            question.Difficulty,
            options,
            Array.IndexOf(options, question.Answer),
            countryName,
            guide,
            section,
            explanation,
            hit.SourceUrl,
            hit.ImageUrl!,
            request.Country?.Trim(),
            request.LesserKnownOnly,
            request.Difficulty,
            request.ChannelId,
            request.UserId,
            nowUtc,
            TimeSpan.FromMinutes(Math.Max(1, settings.RevealAfterMinutes)),
            SpeedOf(settings),
            question.HowToTell,
            question.DecoyNotes.Count > 0 ? [.. options.Select(option => question.NoteOn(option) ?? string.Empty)] : null,
            request.Topic);
    }

    /// <summary>How right answers' points fall with time (#578); null when speed points are off.</summary>
    /// <summary>The guide a picture is from, its section, and its words as a question's explanation.</summary>
    internal static (string Guide, string Section, string Explanation) GuideOf(KnowledgeHit hit, int maxLength = MaxExplanationLength)
    {
        var guide = string.IsNullOrWhiteSpace(hit.Title) ? "a community guide" : hit.Title.Trim();
        var section = SectionLabel.Clean(hit.SectionPath);
        if (section.StartsWith(guide, StringComparison.OrdinalIgnoreCase))
        {
            section = section[guide.Length..].TrimStart(' ', '>', '—').Trim();
        }

        var explanation = string.Join(' ', hit.Text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        if (explanation.Length > maxLength)
        {
            explanation = $"{explanation[..maxLength].TrimEnd()}…";
        }

        return (guide, section, explanation);
    }

    /// <summary>A country as a member typed it: the index's spellings to draw by, and the name a question uses.</summary>
    public static Result<(IReadOnlyList<string> Spellings, string Name)> ResolveCountry(CountryGazetteer gazetteer, string country)
    {
        ArgumentNullException.ThrowIfNull(gazetteer);
        ArgumentException.ThrowIfNullOrWhiteSpace(country);

        var mentions = gazetteer.Resolve(country);
        if (mentions.Count != 1)
        {
            return Error.Validation(QuizErrorCodes.UnknownCountry,
                mentions.Count == 0
                    ? $"No indexed guide covers '{country.Trim()}'."
                    : $"'{country.Trim()}' is several countries; name one.");
        }

        var name = IsoCountries.Resolve(mentions[0].Name, gazetteer) is { } code
            ? IsoCountries.NameOf(code)
            : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(mentions[0].Name);
        return (mentions[0].IndexNames, name);
    }

    public static AiQuizSpeedRule? SpeedOf(AiQuizConfiguration settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Speed is { Enabled: true } speed
            ? new AiQuizSpeedRule(TimeSpan.FromSeconds(speed.FullPointsSeconds), speed.LowestPercent)
            : null;
    }

    /// <param name="KindGroups">The kinds of question asked, a group at a time: each group drawn together, the next only when it has none.</param>
    private sealed record QuizWanted(
        IReadOnlyList<IReadOnlyList<AiQuizQuestionKind>> KindGroups,
        IReadOnlyList<AiQuizDifficulty> Difficulties,
        AiQuizTopic? Topic,
        IReadOnlySet<Guid> ExcludedChunkIds)
    {
        /// <summary>The item's first question of one of the kinds, at a difficulty wanted and not retired; null when it has none.</summary>
        public AiQuizItemQuestion? QuestionOf(
            AiQuizItem item,
            IReadOnlyList<AiQuizQuestionKind> kinds,
            IReadOnlyCollection<(Guid ChunkId, AiQuizQuestionKind Kind)> retired) =>
            (Topic is { } topic && item.Topic != topic) || ExcludedChunkIds.Contains(item.ChunkId)
                ? null
                : kinds.Select(item.QuestionOf).FirstOrDefault(question =>
                question is not null
                && Difficulties.Contains(question.Difficulty)
                && !retired.Contains((item.ChunkId, question.Kind)));
    }

    [LoggerMessage(LogLevel.Information, "Quiz: asking {SourceUrl} as a {Kind} question ({Difficulty}) for {Country}.")]
    static partial void LogStarted(ILogger logger, string sourceUrl, AiQuizQuestionKind kind, AiQuizDifficulty difficulty, string country);

    [LoggerMessage(LogLevel.Information, "Quiz: {Count} rated picture(s) have a map set over the photo's edge; their country and regional questions are dropped.")]
    static partial void LogInsetMaps(ILogger logger, int count);

    [LoggerMessage(LogLevel.Information, "Quiz: nothing ready for {Country}, {Difficulty}, {Topic} (lesser-known only: {LesserKnown}).")]
    static partial void LogNotReady(ILogger logger, string country, string difficulty, string topic, bool lesserKnown);
}
