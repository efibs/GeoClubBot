using Configuration;
using Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Retrieval;
using UseCases.UseCases.AI.Tools;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>
/// Builds a "which one is from X" question (#580): a rated picture from X and its three closest look-alikes
/// from three other countries, found by the picture's stored image vector, each a picture the rating found
/// fair to ask. The four are composed into one picture lettered A–D, and a free vision model confirms they
/// show the same kind of thing and that none names its country (one request) before it is asked.
/// </summary>
public sealed partial class QuizLookAlikeQuestion(
    IKnowledgeIndex knowledgeIndex,
    IAiQuizItemRepository items,
    IAiQuizReportRepository reports,
    IImageRelay imageRelay,
    IQuizPictureComposer composer,
    QuizPictureRater rater,
    IChatModelClient chatClient,
    IChatModelCatalog modelCatalog,
    IAiBudgetRepository budget,
    TimeProvider timeProvider,
    ILogger<QuizLookAlikeQuestion> logger)
{
    /// <summary>The answers' labels, the composed picture's letters.</summary>
    public static readonly IReadOnlyList<string> Letters = ["A", "B", "C", "D"];

    /// <summary>Pictures from X tried, each costing a check request when its look-alikes are found.</summary>
    private const int MaxTargets = 3;

    private const int TargetsDrawn = 8;

    /// <summary>Look-alikes read per picture: enough that three of other countries pass the rating's checks.</summary>
    private const int LookAlikesRead = 40;

    /// <summary>How much of a look-alike's guide words a wrong answer's note shows.</summary>
    private const int NoteLength = 220;

    /// <summary>The question, or null when none could be built: nothing fitting, no model or no allowance to check it.</summary>
    public async Task<AiQuizRound?> BuildAsync(
        StartQuizRoundCommand request,
        IReadOnlyList<string>? countrySpellings,
        AiQuizConfiguration settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(settings);

        var drawn = await items.DrawAsync(
                new QuizItemDraw(
                    [AiQuizQuestionKind.Country, AiQuizQuestionKind.Region, AiQuizQuestionKind.Clue],
                    [AiQuizDifficulty.Easy, AiQuizDifficulty.Medium, AiQuizDifficulty.Hard],
                    rater.Version,
                    countrySpellings?.ToList(),
                    request.LesserKnownOnly ? MainGuideOverlap.MainGuide : null,
                    request.Topic,
                    request.ExcludedChunkIds is { Count: > 0 } excluded ? [.. excluded] : null),
                TargetsDrawn,
                cancellationToken)
            .ConfigureAwait(false);
        if (drawn.Count == 0)
        {
            return null;
        }

        var retired = await reports.ReadRetiredAsync([.. drawn.Select(item => item.ChunkId)], cancellationToken).ConfigureAwait(false);
        var hits = await knowledgeIndex.ReadChunksAsync([.. drawn.Select(item => item.ChunkId)], cancellationToken).ConfigureAwait(false);
        var targets = hits
            .Where(hit => hit.ImageUrl is not null && QuizPictureRater.CountryCodeOf(hit) is not null)
            .Where(hit => !retired.Contains((hit.Id, AiQuizQuestionKind.WhichOne)));

        var tried = 0;
        foreach (var target in targets)
        {
            // A map set over the photo's edge shows the country (#625).
            if (await rater.HasInsetMapAsync(target, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            if (tried++ == MaxTargets)
            {
                break;
            }

            var pictures = await FindLookAlikesAsync(target, cancellationToken).ConfigureAwait(false);
            if (pictures is null)
            {
                continue;
            }

            var order = Enumerable.Range(0, Letters.Count).ToArray();
            Random.Shared.Shuffle(order);
            var shown = order.Select(index => pictures[index]).ToList();
            var composed = composer.Compose([.. shown.Select(picture => picture.Bytes)]);
            if (composed is null)
            {
                continue;
            }

            var countries = shown.Select(picture => IsoCountries.NameOf(picture.Code)).ToList();
            switch (await CheckAsync(composed, countries, cancellationToken).ConfigureAwait(false))
            {
                case CheckOutcome.Unavailable:
                    return null;
                case CheckOutcome.Rejected:
                    LogRejected(logger, target.SourceUrl, string.Join(", ", countries));
                    continue;
            }

            var stored = await imageRelay.StoreAsync(composed, "image/jpeg", cancellationToken).ConfigureAwait(false);
            if (stored.IsFailure)
            {
                LogNotStored(logger, stored.Error.Message);
                return null;
            }

            var correct = Array.IndexOf(order, 0);
            LogBuilt(logger, target.SourceUrl, string.Join(", ", countries));
            return ToRound(request, settings, target, shown, correct, stored.Value);
        }

        return null;
    }

    private AiQuizRound ToRound(
        StartQuizRoundCommand request,
        AiQuizConfiguration settings,
        KnowledgeHit target,
        IReadOnlyList<LookAlike> shown,
        int correct,
        string imageUrl)
    {
        var (guide, section, explanation) = StartQuizRoundHandler.GuideOf(target);
        var notes = shown
            .Select((picture, index) => index == correct
                ? string.Empty
                : $"{IsoCountries.NameOf(picture.Code)}: {StartQuizRoundHandler.GuideOf(picture.Hit, NoteLength).Explanation}")
            .ToList();

        return AiQuizRound.Create(
            target.Id,
            AiQuizQuestionKind.WhichOne,
            request.Difficulty ?? AiQuizDifficulty.Medium,
            Letters,
            correct,
            IsoCountries.NameOf(shown[correct].Code),
            guide,
            section,
            explanation,
            target.SourceUrl,
            imageUrl,
            request.Country?.Trim(),
            request.LesserKnownOnly,
            request.Difficulty,
            request.ChannelId,
            request.UserId,
            timeProvider.GetUtcNow(),
            TimeSpan.FromMinutes(Math.Max(1, settings.RevealAfterMinutes)),
            StartQuizRoundHandler.SpeedOf(settings),
            optionNotes: notes,
            askedTopic: request.Topic);
    }

    /// <summary>The picture first, then its three closest look-alikes of three other countries; null when fewer fit.</summary>
    private async Task<IReadOnlyList<LookAlike>?> FindLookAlikesAsync(KnowledgeHit target, CancellationToken cancellationToken)
    {
        var code = QuizPictureRater.CountryCodeOf(target)!;
        if (await ReadBytesAsync(target, cancellationToken).ConfigureAwait(false) is not { } targetBytes)
        {
            return null;
        }

        var candidates = await knowledgeIndex.ReadLookAlikesAsync(target, [target.Country!], LookAlikesRead, cancellationToken).ConfigureAwait(false);
        var askable = await items.ReadAskableAsync([.. candidates.Select(hit => hit.Id)], rater.Version, cancellationToken).ConfigureAwait(false);

        var pictures = new List<LookAlike> { new(target, code, targetBytes) };
        var countries = new HashSet<string>(StringComparer.Ordinal) { code };
        foreach (var candidate in candidates)
        {
            if (pictures.Count == Letters.Count)
            {
                break;
            }

            var other = QuizPictureRater.CountryCodeOf(candidate);
            if (candidate.ImageUrl is null
                || !askable.Contains(candidate.Id)
                || other is null
                || !countries.Add(other))
            {
                continue;
            }

            if (!await rater.HasInsetMapAsync(candidate, cancellationToken).ConfigureAwait(false)
                && await ReadBytesAsync(candidate, cancellationToken).ConfigureAwait(false) is { } bytes)
            {
                pictures.Add(new LookAlike(candidate, other, bytes));
            }
            else
            {
                countries.Remove(other);
            }
        }

        return pictures.Count == Letters.Count ? pictures : null;
    }

    /// <summary>A picture's bytes from the relay, copied there first when it is not yet; null when it cannot be read.</summary>
    private async Task<byte[]?> ReadBytesAsync(KnowledgeHit picture, CancellationToken cancellationToken)
    {
        var relayed = await imageRelay.ResolveAsync(picture.ImageUrl!, cancellationToken).ConfigureAwait(false);
        if (!RelayedImageUrl.TryReadName(relayed, out var name)
            || await imageRelay.ReadAsync(name, cancellationToken).ConfigureAwait(false) is not { } stored)
        {
            return null;
        }

        await using (stored.Content.ConfigureAwait(false))
        {
            using var copy = new MemoryStream();
            await stored.Content.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            return copy.ToArray();
        }
    }

    private async Task<CheckOutcome> CheckAsync(byte[] composed, IReadOnlyList<string> countries, CancellationToken cancellationToken)
    {
        var chain = await rater.ReadChainAsync(cancellationToken).ConfigureAwait(false);
        if (chain.Count == 0 || !await rater.TryReserveAsync(100, cancellationToken).ConfigureAwait(false))
        {
            LogNoCheck(logger);
            return CheckOutcome.Unavailable;
        }

        var image = $"data:image/jpeg;base64,{Convert.ToBase64String(composed)}";
        var completion = await chatClient.CompleteAsync(
                new AiChatRequest(chain, QuizLookAlikeCheckPrompt.BuildMessages(image, countries), QuizLookAlikeCheckPrompt.Temperature,
                    QuizLookAlikeCheckPrompt.MaxReplyTokens),
                cancellationToken)
            .ConfigureAwait(false);
        if (completion.IsFailure)
        {
            modelCatalog.ReportFailedRequest(chain, completion.Error);
            LogCheckFailed(logger, completion.Error.Message);
            return CheckOutcome.Unavailable;
        }

        var response = completion.Value;
        modelCatalog.ReportChainOutcome(chain, response.ModelUsed);
        await budget.RecordTokenUsageAsync(DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
                response.Usage.PromptTokens, response.Usage.CompletionTokens, cancellationToken)
            .ConfigureAwait(false);
        return !modelCatalog.IsUnfitToAnswer(response.ModelUsed) && QuizLookAlikeCheckPrompt.Parse(response.Text).Fits
            ? CheckOutcome.Fits
            : CheckOutcome.Rejected;
    }

    private sealed record LookAlike(KnowledgeHit Hit, string Code, byte[] Bytes);

    private enum CheckOutcome
    {
        Fits,
        Rejected,
        Unavailable
    }

    [LoggerMessage(LogLevel.Information, "Quiz: which-one question from {SourceUrl} built with {Countries}.")]
    static partial void LogBuilt(ILogger logger, string sourceUrl, string countries);

    [LoggerMessage(LogLevel.Information, "Quiz: the look-alikes of {SourceUrl} ({Countries}) were judged not to fit.")]
    static partial void LogRejected(ILogger logger, string sourceUrl, string countries);

    [LoggerMessage(LogLevel.Warning, "Quiz: no model or allowance to check a which-one question.")]
    static partial void LogNoCheck(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "Quiz: the which-one check failed: {Reason}")]
    static partial void LogCheckFailed(ILogger logger, string reason);

    [LoggerMessage(LogLevel.Warning, "Quiz: the composed which-one picture could not be stored: {Reason}")]
    static partial void LogNotStored(ILogger logger, string reason);
}
