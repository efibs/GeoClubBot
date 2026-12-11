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
public sealed record ReleaseNotesWriteOutcome(ReleaseNotesWriteKind Kind, string? Text = null, string? Model = null, string? Reason = null);

/// <summary>
/// Has the AI write a release's notes (#573): one request, claimed from the day's whole allowance first, as
/// an answer does, and given back when no model is free. Never throws for a failed request.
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

    public async Task<ReleaseNotesWriteOutcome> WriteAsync(ReleaseNotesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ai = aiConfiguration.Value;
        if (!ai.Active)
        {
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "the AI is turned off");
        }

        var settings = configuration.Value.Ai;
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        if (!await budget.TryReserveRequestsAsync(today, 1, ai.OpenRouter.DailyRequestBudget, cancellationToken).ConfigureAwait(false))
        {
            LogBudgetSpent(logger, request.ToVersion);
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "the day's AI allowance is spent");
        }

        var messages = ReleaseNotesPrompt.BuildMessages(request);
        var promptTokens = messages.Sum(message => message.ToPlainText().Length) / CharactersPerToken;
        var maxReplyTokens = Math.Max(500, settings.MaxReplyTokens);
        var chain = await modelCatalog.ReadChainAsync(
                new ChatModelRequirements(MinContextLength: Math.Max(ai.OpenRouter.MinContextLength, promptTokens + maxReplyTokens)),
                cancellationToken)
            .ConfigureAwait(false);
        if (chain.Count == 0)
        {
            LogNoModel(logger, request.ToVersion);
            await budget.ReleaseRequestsAsync(today, 1, cancellationToken).ConfigureAwait(false);
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "no free AI model can take that much text today");
        }

        Result<AiChatResponse> completion;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, settings.TimeoutSeconds)));
            try
            {
                completion = await chatClient.CompleteAsync(
                        new AiChatRequest(chain, messages, ReleaseNotesPrompt.Temperature, maxReplyTokens,
                            Reasoning: QuizPictureRater.ReasoningOf(settings.Reasoning)),
                        timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                completion = Error.Unexpected(ChatErrorCodes.TimedOut, "The model did not write the release notes in time.");
            }
        }

        if (completion.IsFailure)
        {
            LogRequestFailed(logger, request.ToVersion, chain[0], completion.Error.Code, completion.Error.Message);
            modelCatalog.ReportFailedRequest(chain, completion.Error);
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Reason: completion.Error.Code == ChatErrorCodes.TimedOut
                ? "the AI model took too long"
                : "the AI request failed");
        }

        var response = completion.Value;
        await budget.RecordTokenUsageAsync(today, response.Usage.PromptTokens, response.Usage.CompletionTokens, cancellationToken)
            .ConfigureAwait(false);
        modelCatalog.ReportChainOutcome(chain, response.ModelUsed);

        if (modelCatalog.IsUnfitToAnswer(response.ModelUsed))
        {
            LogUnusable(logger, request.ToVersion, response.ModelUsed, "the model is one that must not answer");
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Model: response.ModelUsed, Reason: "the AI model's reply was unusable");
        }

        if (GarbledTextDetector.IsGarbled(response.Text))
        {
            LogUnusable(logger, request.ToVersion, response.ModelUsed, "garbled text");
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Model: response.ModelUsed, Reason: "the AI model's reply was garbled");
        }

        var content = ReleaseNotesPrompt.Parse(response.Text);
        if (content is null)
        {
            LogUnusable(logger, request.ToVersion, response.ModelUsed, Shorten(response.Text));
            return new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Model: response.ModelUsed, Reason: "the AI model's reply was not in the form asked for");
        }

        LogWritten(logger, request.ToVersion, response.ModelUsed, content.ItemCount);
        return new ReleaseNotesWriteOutcome(
            ReleaseNotesWriteKind.Written,
            ReleaseNotesText.Render(content, request.Changes.DependencyUpdates),
            response.ModelUsed);
    }

    private static string Shorten(string? text)
    {
        var flat = string.Join(' ', (text ?? string.Empty).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return flat.Length == 0 ? "(nothing)" : flat.Length <= 160 ? flat : $"{flat[..160]}…";
    }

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
