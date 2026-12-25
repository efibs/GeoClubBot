using Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Quiz;
using Utilities;

namespace UseCases.UseCases.ReleaseNotes;

public enum ReleaseNotesWriteKind
{
    /// <summary>The AI wrote notes in the form asked for.</summary>
    Written,

    /// <summary>A request was made and spent, but brought nothing usable: it failed, timed out, or the reply was not the form.</summary>
    Failed,

    /// <summary>No request was made: the AI is off, the day's allowance is spent, or no model is free.</summary>
    Unavailable
}

/// <param name="Text">For notes written, their text as members will read it.</param>
/// <param name="Model">The model that answered, when one did.</param>
/// <param name="Reason">Why nothing was written, in words an admin can read.</param>
/// <param name="FailedModels">
/// The models to pass over when these notes are tried again, replacing those remembered so far; null when no
/// request was made.
/// </param>
public sealed record ReleaseNotesWriteOutcome(
    ReleaseNotesWriteKind Kind,
    string? Text = null,
    string? Model = null,
    string? Reason = null,
    IReadOnlyList<string>? FailedModels = null);

/// <summary>
/// Has the AI write a release's notes (#573): each request is claimed from the day's whole allowance first, as
/// an answer's is, and given back when no model is free. A model that fails or replies with nothing usable is
/// followed by one not yet asked, up to <see cref="ReleaseNotesAiConfiguration.MaxRequestsPerAttempt"/>
/// requests (#693). Never throws for a failed request.
/// </summary>
public sealed partial class ReleaseNotesWriter(
    IChatModelClient chatClient,
    IChatModelCatalog modelCatalog,
    IAiBudgetRepository budget,
    IOptions<AiConfiguration> aiConfiguration,
    IOptions<ReleaseNotesConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<ReleaseNotesWriter> logger)
{
    /// <summary>Characters per token assumed when sizing the context a model needs; few enough to err on the safe side.</summary>
    private const int CharactersPerToken = 3;

    /// <summary>
    /// How much later than the client this gives up on a request, as a backstop only: the client's own limit
    /// can say how much of the reply had arrived.
    /// </summary>
    private static readonly TimeSpan BackstopDelay = TimeSpan.FromSeconds(5);

    /// <param name="failedBefore">
    /// Models that failed for these notes in earlier attempts. They are passed over until no other vetted model
    /// is left; then all get another chance, before the fallback router picks one at random.
    /// </param>
    public async Task<ReleaseNotesWriteOutcome> WriteAsync(
        ReleaseNotesRequest request,
        IReadOnlyCollection<string> failedBefore,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(failedBefore);

        var ai = aiConfiguration.Value;
        if (!ai.Active)
        {
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "the AI is turned off");
        }

        var settings = configuration.Value.Ai;
        var messages = ReleaseNotesPrompt.BuildMessages(request, settings.MaxChangeCharacters);
        var promptCharacters = messages.Sum(message => message.ToPlainText().Length);
        var maxReplyTokens = Math.Max(500, settings.MaxReplyTokens);
        var requirements = new ChatModelRequirements(
            MinContextLength: Math.Max(ai.OpenRouter.MinContextLength, promptCharacters / CharactersPerToken + maxReplyTokens));

        var failed = new HashSet<string>(failedBefore, StringComparer.OrdinalIgnoreCase);
        var failedNow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var maxRequests = Math.Max(1, settings.MaxRequestsPerAttempt);
        ReleaseNotesWriteOutcome? lastFailure = null;
        var requests = 0;

        while (requests < maxRequests)
        {
            var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            if (!await budget.TryReserveRequestsAsync(today, 1, ai.OpenRouter.DailyRequestBudget, cancellationToken).ConfigureAwait(false))
            {
                LogBudgetSpent(logger, request.ToVersion);
                lastFailure ??= new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "the day's AI allowance is spent");
                break;
            }

            var chain = await ReadChainAsync(requirements, failed, failedNow, cancellationToken).ConfigureAwait(false);
            if (chain.Count == 0)
            {
                LogNoModel(logger, request.ToVersion);
                await budget.ReleaseRequestsAsync(today, 1, cancellationToken).ConfigureAwait(false);
                lastFailure ??= new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "no free AI model can take that much text today");
                break;
            }

            requests++;
            LogAsking(logger, request.ToVersion, chain[0], requests, maxRequests, promptCharacters, request.Changes.Changes.Count);
            var (outcome, blamed, mayRetry) = await AskAsync(request, chain, messages, maxReplyTokens, settings, today, cancellationToken)
                .ConfigureAwait(false);
            failed.UnionWith(blamed);
            failedNow.UnionWith(blamed);
            if (outcome.Kind == ReleaseNotesWriteKind.Written)
            {
                return outcome with { FailedModels = [.. failed] };
            }

            lastFailure = outcome;
            if (!mayRetry)
            {
                break;
            }
        }

        if (requests == 0)
        {
            return lastFailure!;
        }

        return lastFailure! with
        {
            Reason = requests > 1 ? $"{lastFailure.Reason} (the last of {requests} requests)" : lastFailure.Reason,
            FailedModels = [.. failed]
        };
    }

    /// <summary>
    /// The models to ask next: none that failed. When only the fallback router is left, the models that failed in
    /// earlier attempts are forgiven first (and dropped from <paramref name="failed"/>): one that was slow hours
    /// ago is a better choice than a model picked at random.
    /// </summary>
    private async Task<IReadOnlyList<string>> ReadChainAsync(
        ChatModelRequirements requirements,
        HashSet<string> failed,
        HashSet<string> failedNow,
        CancellationToken cancellationToken)
    {
        var chain = await ReadAsync(failed).ConfigureAwait(false);
        var fallback = aiConfiguration.Value.OpenRouter.FallbackModelId;
        if (failed.Count > failedNow.Count
            && chain.All(model => string.Equals(model, fallback, StringComparison.OrdinalIgnoreCase)))
        {
            failed.IntersectWith(failedNow);
            chain = await ReadAsync(failed).ConfigureAwait(false);
        }

        return chain;

        Task<IReadOnlyList<string>> ReadAsync(HashSet<string> excluded) =>
            modelCatalog.ReadChainAsync(
                excluded.Count > 0
                    ? requirements with { ExcludedModelIds = new HashSet<string>(excluded, StringComparer.OrdinalIgnoreCase) }
                    : requirements,
                cancellationToken);
    }

    /// <summary>
    /// Makes one request; says which models it speaks against, and whether asking others could help (not when the
    /// provider is out, throttling the bot or refusing the request itself).
    /// </summary>
    private async Task<(ReleaseNotesWriteOutcome Outcome, IReadOnlyList<string> Blamed, bool MayRetry)> AskAsync(
        ReleaseNotesRequest request,
        IReadOnlyList<string> chain,
        IReadOnlyList<AiChatMessage> messages,
        int maxReplyTokens,
        ReleaseNotesAiConfiguration settings,
        DateOnly day,
        CancellationToken cancellationToken)
    {
        var completion = await CompleteAsync(chain, messages, maxReplyTokens, settings, cancellationToken).ConfigureAwait(false);
        if (completion.IsFailure)
        {
            var error = completion.Error;
            LogRequestFailed(logger, request.ToVersion, chain[0], error.Code, error.Message);
            modelCatalog.ReportFailedRequest(chain, error);

            var reason = error.Code == ChatErrorCodes.TimedOut ? "the AI model took too long" : "the AI request failed";
            IReadOnlyList<string> blamed = AnswerAttemptPolicy.AssignBlame(error) switch
            {
                AnswerFailureBlame.WholeChain => chain,
                AnswerFailureBlame.FirstModel or AnswerFailureBlame.FirstModelUnfit => [chain[0]],
                _ => []
            };

            // Nobody waits for the notes live, so a slow failure is no reason to stop.
            var mayRetry = blamed.Count > 0 && AnswerAttemptPolicy.ShouldRetry(error, TimeSpan.Zero, TimeSpan.Zero);
            return (new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Reason: reason), blamed, mayRetry);
        }

        var response = completion.Value;
        await budget.RecordTokenUsageAsync(day, response.Usage.PromptTokens, response.Usage.CompletionTokens, cancellationToken)
            .ConfigureAwait(false);
        modelCatalog.ReportChainOutcome(chain, response.ModelUsed);

        if (modelCatalog.IsUnfitToAnswer(response.ModelUsed))
        {
            return Unusable("the AI model's reply was unusable", "the model is one that must not answer");
        }

        if (GarbledTextDetector.IsGarbled(response.Text))
        {
            return Unusable("the AI model's reply was garbled", "garbled text");
        }

        var content = ReleaseNotesPrompt.Parse(response.Text);
        if (content is null)
        {
            return Unusable("the AI model's reply was not in the form asked for", Shorten(response.Text));
        }

        LogWritten(logger, request.ToVersion, response.ModelUsed, content.ItemCount);
        var text = ReleaseNotesText.Render(content, request.Changes.DependencyUpdates);
        return (new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Written, text, response.ModelUsed), [], false);

        (ReleaseNotesWriteOutcome, IReadOnlyList<string>, bool) Unusable(string reason, string reply)
        {
            LogUnusable(logger, request.ToVersion, response.ModelUsed, reply);
            return (new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Model: response.ModelUsed, Reason: reason),
                BlamedForReply(chain, response.ModelUsed), true);
        }
    }

    private async Task<Result<AiChatResponse>> CompleteAsync(
        IReadOnlyList<string> chain,
        IReadOnlyList<AiChatMessage> messages,
        int maxReplyTokens,
        ReleaseNotesAiConfiguration settings,
        CancellationToken cancellationToken)
    {
        var limit = TimeSpan.FromSeconds(Math.Max(5, settings.TimeoutSeconds));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit + BackstopDelay);
        try
        {
            var completion = await chatClient.CompleteAsync(
                    new AiChatRequest(chain, messages, ReleaseNotesPrompt.Temperature, maxReplyTokens,
                        Reasoning: QuizPictureRater.ReasoningOf(settings.Reasoning), Timeout: limit),
                    timeout.Token)
                .ConfigureAwait(false);

            // The client reports a cancelled request as an unreachable provider, which asks no other model.
            if (completion.IsSuccess || !timeout.IsCancellationRequested)
            {
                return completion;
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }

        return Error.Unexpected(ChatErrorCodes.TimedOut, "The model did not write the release notes in time.");
    }

    /// <summary>
    /// The model whose reply was unusable. One from outside the chain is the fallback router's pick, or the head
    /// under another name; the entry it answered for is passed over too, or it would be asked again.
    /// </summary>
    private IReadOnlyList<string> BlamedForReply(IReadOnlyList<string> chain, string answeredBy)
    {
        if (chain.Contains(answeredBy, StringComparer.OrdinalIgnoreCase))
        {
            return [answeredBy];
        }

        var fallback = aiConfiguration.Value.OpenRouter.FallbackModelId;
        return [answeredBy, chain.FirstOrDefault(model => string.Equals(model, fallback, StringComparison.OrdinalIgnoreCase)) ?? chain[0]];
    }

    private static string Shorten(string? text)
    {
        var flat = string.Join(' ', (text ?? string.Empty).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return flat.Length == 0 ? "(nothing)" : flat.Length <= 160 ? flat : $"{flat[..160]}…";
    }

    [LoggerMessage(LogLevel.Information,
        "Release notes for {Version}: asking {Model} (request {Request} of at most {MaxRequests}) with a prompt of {Characters} characters on {Changes} change(s).")]
    static partial void LogAsking(ILogger logger, string version, string model, int request, int maxRequests, int characters, int changes);

    [LoggerMessage(LogLevel.Information, "Release notes for {Version}: {Model} wrote {Items} items.")]
    static partial void LogWritten(ILogger logger, string version, string model, int items);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: no usable reply from {Model} ({Reply}).")]
    static partial void LogUnusable(ILogger logger, string version, string model, string reply);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: the request to {Model} failed ({Code}): {Reason}")]
    static partial void LogRequestFailed(ILogger logger, string version, string model, string code, string reason);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: the day's AI allowance is spent.")]
    static partial void LogBudgetSpent(ILogger logger, string version);

    [LoggerMessage(LogLevel.Warning, "Release notes for {Version}: no free model can take the prompt today.")]
    static partial void LogNoModel(ILogger logger, string version);
}
