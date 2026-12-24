using Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Tools;
using Utilities;

namespace UseCases.UseCases.AI.ClueOfTheDay;

public enum ClueCheckOutcomeKind
{
    /// <summary>The model found the clue worth posting and wrote its explanation.</summary>
    Approved,

    /// <summary>The model turned the clue down: no clue in the picture, or words that tell nothing alone.</summary>
    Rejected,

    /// <summary>The request was made but brought no verdict (failed, timed out, an unusable reply); the next candidate may fare better.</summary>
    Failed,

    /// <summary>No request could be made: no vision model is free today, the allowance is spent, or the provider is rate-limiting.</summary>
    Unavailable
}

/// <param name="Explanation">For an approved clue, the post's own words; null when they were not fit to post, and the guide's words stand alone.</param>
/// <param name="Reason">For a rejected clue, why.</param>
/// <param name="Model">The model that looked, when one did.</param>
public sealed record ClueCheckOutcome(ClueCheckOutcomeKind Kind, string? Explanation = null, string? Reason = null, string? Model = null);

/// <summary>
/// Has a free vision model look at one candidate clue of the day before it is posted (#555,
/// <see cref="ClueOfTheDayCheckPrompt"/>). Each look claims one request from the day's whole allowance
/// first, as an answer does, and gives it back when no model is free. Never throws for a failed request.
/// </summary>
public sealed partial class ClueOfTheDayCheck(
    IChatModelClient chatClient,
    IChatModelCatalog modelCatalog,
    IImageRelay imageRelay,
    IAiBudgetRepository budget,
    IOptions<AiConfiguration> aiConfiguration,
    IOptions<AiClueOfTheDayConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<ClueOfTheDayCheck> logger)
{
    public async Task<ClueCheckOutcome> CheckAsync(KnowledgeHit clue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clue);
        if (string.IsNullOrWhiteSpace(clue.ImageUrl))
        {
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Rejected, Reason: "no picture");
        }

        var ai = aiConfiguration.Value;
        var settings = configuration.Value.Check;
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        if (!await budget.TryReserveRequestsAsync(today, 1, ai.OpenRouter.DailyRequestBudget, cancellationToken).ConfigureAwait(false))
        {
            LogBudgetSpent(logger);
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Unavailable);
        }

        var chain = await modelCatalog.ReadChainAsync(
                new ChatModelRequirements(NeedsImageInput: true, MinContextLength: ai.OpenRouter.MinContextLength),
                cancellationToken)
            .ConfigureAwait(false);
        if (chain.Count == 0)
        {
            LogNoModel(logger);
            await budget.ReleaseRequestsAsync(today, 1, cancellationToken).ConfigureAwait(false);
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Unavailable);
        }

        // Inline when the relay holds a copy, so the look never depends on the provider reaching this host.
        var inline = await imageRelay.ReadAsDataUrlAsync(clue.ImageUrl, cancellationToken).ConfigureAwait(false);
        var image = string.IsNullOrEmpty(inline) ? clue.ImageUrl : inline;
        var countryCode = IsoCountries.Resolve(clue.Country, IsoCountries.Gazetteer);
        var messages = ClueOfTheDayCheckPrompt.BuildMessages(clue, countryCode is null ? clue.Country : IsoCountries.NameOf(countryCode), image);

        Result<AiChatResponse> completion;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, settings.TimeoutSeconds)));
            try
            {
                completion = await chatClient.CompleteAsync(
                        new AiChatRequest(chain, messages, ClueOfTheDayCheckPrompt.Temperature, Math.Max(100, settings.MaxReplyTokens),
                            Reasoning: QuizPictureRater.ReasoningOf(settings.Reasoning)),
                        timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                completion = Error.Unexpected(ChatErrorCodes.TimedOut, "The model did not look at the clue in time.");
            }
        }

        if (completion.IsFailure)
        {
            LogRequestFailed(logger, clue.ImageUrl, chain[0], completion.Error.Code, completion.Error.Message);
            modelCatalog.ReportFailedRequest(chain, completion.Error);
            return new ClueCheckOutcome(completion.Error.Code == ChatErrorCodes.RateLimited
                ? ClueCheckOutcomeKind.Unavailable
                : ClueCheckOutcomeKind.Failed);
        }

        var response = completion.Value;
        await budget.RecordTokenUsageAsync(today, response.Usage.PromptTokens, response.Usage.CompletionTokens, cancellationToken)
            .ConfigureAwait(false);
        modelCatalog.ReportChainOutcome(chain, response.ModelUsed);

        if (modelCatalog.IsUnfitToAnswer(response.ModelUsed))
        {
            LogUnusable(logger, clue.ImageUrl, response.ModelUsed, "the model is one that must not answer");
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Failed, Model: response.ModelUsed);
        }

        var verdict = ClueOfTheDayCheckPrompt.Parse(response.Text);
        if (!verdict.Understood)
        {
            LogUnusable(logger, clue.ImageUrl, response.ModelUsed, Shorten(response.Text));
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Failed, Model: response.ModelUsed);
        }

        if (!verdict.Usable)
        {
            LogRejected(logger, clue.ImageUrl, response.ModelUsed, verdict.Reason ?? "no reason given");
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Rejected, Reason: verdict.Reason, Model: response.ModelUsed);
        }

        if (verdict.Explanation is { } explanation && ClueOfTheDayCheckPrompt.NamesARoadNumberOfItsOwn(explanation, clue))
        {
            // The clue is still a good one; only the words about it are not.
            LogExplanationDropped(logger, clue.ImageUrl, response.ModelUsed, explanation);
            return new ClueCheckOutcome(ClueCheckOutcomeKind.Approved, Model: response.ModelUsed);
        }

        LogApproved(logger, clue.ImageUrl, response.ModelUsed);
        return new ClueCheckOutcome(ClueCheckOutcomeKind.Approved, verdict.Explanation, Model: response.ModelUsed);
    }

    private static string Shorten(string? text)
    {
        var flat = string.Join(' ', (text ?? string.Empty).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return flat.Length == 0 ? "(nothing)" : flat.Length <= 160 ? flat : $"{flat[..160]}…";
    }

    [LoggerMessage(LogLevel.Information, "Clue of the day: {Model} approved {ImageUrl}.")]
    static partial void LogApproved(ILogger logger, string imageUrl, string model);

    [LoggerMessage(LogLevel.Warning, "Clue of the day: {Model} approved {ImageUrl}, but its explanation gives a road number the guide does not; posting the guide's words alone. ({Explanation})")]
    static partial void LogExplanationDropped(ILogger logger, string imageUrl, string model, string explanation);

    [LoggerMessage(LogLevel.Information, "Clue of the day: {Model} turned down {ImageUrl}: {Reason}")]
    static partial void LogRejected(ILogger logger, string imageUrl, string model, string reason);

    [LoggerMessage(LogLevel.Warning, "Clue of the day: no usable verdict on {ImageUrl} from {Model} ({Reply}).")]
    static partial void LogUnusable(ILogger logger, string imageUrl, string model, string reply);

    [LoggerMessage(LogLevel.Warning, "Clue of the day: could not check {ImageUrl} with {Model} ({Code}): {Reason}")]
    static partial void LogRequestFailed(ILogger logger, string imageUrl, string model, string code, string reason);

    [LoggerMessage(LogLevel.Warning, "Clue of the day: the day's AI allowance is spent; the clue is posted unchecked.")]
    static partial void LogBudgetSpent(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "Clue of the day: no free vision model today; the clue is posted unchecked.")]
    static partial void LogNoModel(ILogger logger);
}
