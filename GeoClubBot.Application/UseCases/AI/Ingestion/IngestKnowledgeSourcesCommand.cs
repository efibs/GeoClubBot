using System.Security.Cryptography;
using System.Text;
using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.AI.Ingestion;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.AI.Ingestion;

/// <param name="SourceType">Restricts the run to one extractor family; null processes anything due.</param>
/// <param name="Force">Ingests even when the content is unchanged, for a deliberate rebuild.</param>
public sealed record IngestKnowledgeSourcesCommand(
    int? MaxSources = null,
    string? SourceType = null,
    bool Force = false) : ICommand<Result<IngestionReport>>;

/// <param name="Failed">Sources that could not be read for a reason that may pass; retried with backoff.</param>
/// <param name="BudgetExhausted">True when the run stopped early because the daily allowance ran out.</param>
/// <param name="RateLimited">
/// True when the run stopped because the provider was still rate-limiting after its window had been
/// waited out — a sign something else is spending the same key. Carrying on would record every remaining
/// source as failed for a reason that has nothing to do with them.
/// </param>
/// <param name="Gone">Sources found deleted upstream; checked again after the recheck interval.</param>
/// <param name="NotPublic">Sources found no longer shared publicly; checked again after the recheck interval.</param>
/// <param name="TooLarge">Of the skipped, those whose every export was too large to take.</param>
/// <param name="HostRefused">
/// Sources left exactly as they were because their host refused a request earlier in the run. Not
/// attempted: a refusing host says nothing about the guides it serves. Their slots go to the next due
/// sources of other hosts.
/// </param>
/// <param name="Removed">
/// Sources whose chunks were removed from the index — still gone a recheck later, or unlisted by every
/// catalogue past the grace period — so answers stop citing links that lead nowhere.
/// </param>
/// <param name="EmbeddingFailed">
/// Sources left exactly as they were because the embedding provider failed on its side (unreachable,
/// overloaded, timed out) — nothing about the source. Not counted as attempted; first in line next run.
/// </param>
/// <param name="EmbedderUnavailable">
/// True when the run stopped after <c>AI:Ingestion:MaxConsecutiveEmbeddingFailures</c> such sources in a
/// row. Carrying on would only spend the allowance on requests an open circuit refuses unsent.
/// </param>
/// <param name="PicturesPaused">
/// True when the provider failed on pictures and the rest of the run indexed text only, its pictures left
/// owed. Pictures and text are screened apart: in December 2026 Nvidia answered every picture with a 503
/// while text went through.
/// </param>
/// <param name="PicturesPostponed">
/// Sources due only for the pictures they owe that were passed over, unfetched, once pictures were paused.
/// Left exactly as they were, so they keep their place in the queue.
/// </param>
public sealed record IngestionReport(
    int Attempted,
    int Ingested,
    int Unchanged,
    int Failed,
    int Skipped,
    int ChunksWritten,
    bool BudgetExhausted,
    bool RateLimited = false,
    int Gone = 0,
    int NotPublic = 0,
    int TooLarge = 0,
    int HostRefused = 0,
    int Removed = 0,
    int EmbeddingFailed = 0,
    bool EmbedderUnavailable = false,
    bool PicturesPaused = false,
    int PicturesPostponed = 0)
{
    /// <summary>Sources that are deleted or no longer shared, together.</summary>
    public int Unavailable => Gone + NotPublic;

    /// <summary>
    /// Whether the embedding provider left work undone that a later run the same day may get through:
    /// it stopped the run, kept rate-limiting, failed sources, or made the run give up on pictures. Not a
    /// spent allowance — a later run would find it spent too.
    /// </summary>
    public bool CutShortByProvider => EmbedderUnavailable || RateLimited || EmbeddingFailed > 0 || PicturesPaused;
}

public sealed partial class IngestKnowledgeSourcesHandler(
    IKnowledgeSourceRepository sources,
    ISourceExtractorRegistry extractors,
    IEmbedder embedder,
    IKnowledgeIndex knowledgeIndex,
    IImageRelay imageRelay,
    IAiBudgetRepository budget,
    IOptions<AiConfiguration> aiConfiguration,
    IOptions<AiIngestionConfiguration> ingestionConfiguration,
    TimeProvider timeProvider,
    ILogger<IngestKnowledgeSourcesHandler> logger)
    : IRequestHandler<IngestKnowledgeSourcesCommand, Result<IngestionReport>>
{
    public async Task<Result<IngestionReport>> Handle(
        IngestKnowledgeSourcesCommand request,
        CancellationToken cancellationToken)
    {
        var settings = ingestionConfiguration.Value;
        var now = DateTimeOffset.UtcNow;
        var limit = Math.Max(1, request.MaxSources ?? settings.MaxSourcesPerRun);
        await knowledgeIndex.EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);

        // Read after the collection is ensured, which settles the embedding model: a source indexed with
        // another model is due now, since its content is in that model's collection (#503).
        var schedule = IngestionSchedule.From(settings, EmbeddingModelKey.Of(embedder));

        // Read as the run goes rather than as a fixed batch, so that the slots of sources passed over for a
        // refusing host go to the next sources of other hosts.
        var due = sources.StreamDueForIngestAsync(
            now,
            schedule,
            // At least one, or a setting of zero would leave every failed source failed for good.
            Math.Max(1, settings.MaxFailingRetriesPerRun),
            request.SourceType,
            request.Force,
            cancellationToken);

        var report = new Counters();

        // Hosts that refused a request this run. One open circuit used to blame every source after it,
        // guide sites the breaker had nothing against included, and back each of them off.
        var refusedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Sources handed to an extractor, a refused one included: the limit bounds the requests a run
        // makes of the guide hosts, and a source passed over for its host makes none.
        var handedOver = 0;

        // Sources in a row of which nothing could be embedded for the provider's own reasons. A source
        // written resets it; one that never reached the embedder (unchanged, refused by its host) says nothing.
        var embeddingFailures = 0;
        var maxEmbeddingFailures = Math.Max(1, settings.MaxConsecutiveEmbeddingFailures);

        var run = new RunState(maxEmbeddingFailures);

        await foreach (var source in due.ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var host = HostOf(source);
            if (refusedHosts.Contains(host))
            {
                // Left exactly as it was, so it keeps its place at the front of the next run's queue.
                report.Apply(Outcome.HostRefused);
                continue;
            }

            if (run.PicturesPaused && !request.Force && source.IsDueOnlyForPictures(now, schedule))
            {
                // All it would get this run is its guide fetched, to be found unchanged. Left exactly as it
                // was, and not handed over, so its slot goes to a source whose text can still be indexed.
                report.Apply(Outcome.PicturesPostponed);
                continue;
            }

            handedOver++;
            var outcome = await IngestOneAsync(source, request.Force, settings, schedule, now, run, cancellationToken)
                .ConfigureAwait(false);

            report.Apply(outcome);

            if (outcome.Kind == OutcomeKind.HostRefused)
            {
                refusedHosts.Add(host);
            }
            else if (outcome.Kind == OutcomeKind.OutOfBudget)
            {
                // Stop the whole run: every remaining source needs embedding requests we no longer
                // have, and attempting them would only earn a stream of rate-limit errors.
                LogBudgetExhausted(logger, report.Attempted);
                break;
            }
            else if (outcome.RateLimited)
            {
                // The request layer has already waited out the provider's window once. Still being
                // limited means the window is being spent elsewhere, and every further source would hit
                // the same wall.
                LogRateLimited(logger, report.Attempted);
                break;
            }

            if (outcome.EmbedderFailed)
            {
                // An overloaded model and then the open circuit after it fail every source the same way,
                // instantly, and each attempt still claims its requests from the day's allowance (#503
                // follow-up: 590 sources marked failed in three nights).
                if (++embeddingFailures >= maxEmbeddingFailures)
                {
                    LogEmbedderUnavailable(logger, embeddingFailures, report.Attempted);
                    report.StopForEmbedder();
                    break;
                }
            }
            else if (outcome.Kind == OutcomeKind.Ingested)
            {
                embeddingFailures = 0;
            }

            if (handedOver >= limit)
            {
                break;
            }
        }

        if (run.PicturesPaused)
        {
            report.PausePictures();
        }

        report.AddRemoved(await RemoveUnlistedSourcesAsync(request.SourceType, settings, now, cancellationToken)
            .ConfigureAwait(false));

        return report.ToReport();
    }

    /// <summary>
    /// The host a source is fetched from. The extractors fetch from the host of the source's own link,
    /// so it is also what a refusal is about; a link that will not parse groups with its own family.
    /// </summary>
    private static string HostOf(KnowledgeSource source) =>
        Uri.TryCreate(source.Url, UriKind.Absolute, out var url) ? url.Host : source.SourceType;

    private async Task<Outcome> IngestOneAsync(
        KnowledgeSource source,
        bool force,
        AiIngestionConfiguration settings,
        KnowledgeSourceSchedule schedule,
        DateTimeOffset now,
        RunState run,
        CancellationToken cancellationToken)
    {
        var extractor = extractors.ResolveByType(source.SourceType);
        if (extractor is null)
        {
            source.MarkSkipped($"No extractor is registered for '{source.SourceType}'.", now);
            LogSourceSkipped(logger, source.SourceType, source.NaturalKey, NoExtractorCode, source.StatusReason!);
            return Outcome.Skipped(tooLarge: false);
        }

        var descriptor = new SourceDescriptor(
            source.SourceType, source.NaturalKey, new Uri(source.Url),
            source.Title, source.Country, source.Continent, source.Author, source.Priority);

        var extracted = await extractor.ExtractAsync(descriptor, cancellationToken).ConfigureAwait(false);
        if (extracted.IsFailure)
        {
            return await RecordExtractionFailureAsync(source, extracted.Error, schedule, now, cancellationToken)
                .ConfigureAwait(false);
        }

        var document = extracted.Value;
        if (document.Chunks.Count == 0)
        {
            source.MarkSkipped("The source contained no indexable content.", now);
            LogSourceSkipped(logger, source.SourceType, source.NaturalKey, NoContentCode, source.StatusReason!);
            return Outcome.Skipped(tooLarge: false);
        }

        if (document.Degraded && source.HoldsIndexedPictures)
        {
            // Text read in place of an export that failed this time. Writing it would sweep every
            // picture indexed from the full export, only for them to be embedded again — at a request
            // per batch of the same daily allowance — once it answers. What is indexed stays, pictures
            // still owed their embedding included: writing over them would also clear the debt.
            source.MarkFailed(
                "The full export failed and only the text could be read; kept the version already indexed with its pictures.",
                now);
            LogSourceFailed(logger, source.SourceType, source.NaturalKey, DegradedCode, source.StatusReason!,
                source.ConsecutiveFailures);
            return Outcome.Failed;
        }

        var chunks = ContentChunker.Chunk(document.Chunks);
        var contentHash = ComputeHash(chunks);

        // Read per source, as the model can change during a run. Recorded with what is written: when it
        // changed while writing, the source no longer matches the model in use and comes due again.
        var embeddingModel = EmbeddingModelKey.Of(embedder);

        if (!force
            && string.Equals(source.ContentHash, contentHash, StringComparison.Ordinal)
            // The same content embedded with another model is in that model's collection, not this one.
            && source.IsIndexedWith(embeddingModel))
        {
            if (source.NeedsImageBackfill && !run.PicturesPaused)
            {
                return await BackfillImagesAsync(source, settings, now, run, cancellationToken).ConfigureAwait(false);
            }

            // With pictures paused, a source owed them that came due for a re-index is still found unchanged,
            // which advances its cadence; the pictures stay owed.
            source.MarkUnchanged(now);
            return Outcome.Unchanged;
        }

        var ingestRun = Guid.NewGuid().ToString("N");
        var written = await WriteAsync(source, descriptor, chunks, ingestRun, settings, run, cancellationToken)
            .ConfigureAwait(false);

        if (written.IsFailure)
        {
            // Neither is the source's fault, so its state is left untouched and it is first in line next
            // run. Recording a rate limit as a failure is what backed off good sources one after another,
            // as each remaining source in the run met the same spent window.
            if (written.Error.Code == BudgetExhaustedCode)
            {
                return Outcome.OutOfBudget;
            }

            if (written.Error.Code == EmbeddingErrorCodes.RateLimited)
            {
                return Outcome.RateLimitedBeforeWriting;
            }

            // Only a rejection is about the request, so only a rejection is the source's failure. The
            // rest — unreachable, overloaded, timed out, an open circuit — is the provider's moment, and
            // recording it against the source backed off every source of a run one after another.
            if (written.Error.Code != EmbeddingErrorCodes.Rejected)
            {
                LogEmbeddingFailed(logger, source.SourceType, source.NaturalKey, written.Error.Code, written.Error.Message);
                return Outcome.EmbeddingFailedBeforeWriting;
            }

            source.MarkFailed(written.Error.Message, now);
            LogSourceFailed(logger, source.SourceType, source.NaturalKey, written.Error.Code, written.Error.Message,
                source.ConsecutiveFailures);
            return Outcome.Failed;
        }

        // Sweep only after a successful write, so the index is never briefly missing this source.
        await knowledgeIndex.SweepAsync(source.SourceType, source.NaturalKey, ingestRun, cancellationToken)
            .ConfigureAwait(false);

        source.MarkIngested(contentHash, document.SourceUpdatedAtUtc, written.Value.ChunkCount,
            written.Value.ImageCount, now, written.Value.ImagesDeferred, embeddingModel);
        LogIngested(logger, source.SourceType, source.NaturalKey, written.Value.ChunkCount, written.Value.ImageCount);

        return Outcome.Ingested(written.Value.ChunkCount, written.Value.RateLimited);
    }

    /// <summary>
    /// Records why a source could not be read, by what can be done about it.
    ///
    /// Each verdict is logged on its own: a failure used to show up only as a count in the run's summary
    /// and a redacted HTTP line, which is how ten broken guides went unnoticed night after night.
    /// </summary>
    private async Task<Outcome> RecordExtractionFailureAsync(
        KnowledgeSource source,
        Error error,
        KnowledgeSourceSchedule schedule,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // About the host, not this source: it is left as it was, like a provider rate limit.
        if (error.Code == SourceExtractionErrorCodes.HostRefused)
        {
            LogHostRefused(logger, HostOf(source), source.SourceType, source.NaturalKey, error.Message);
            return Outcome.HostRefused;
        }

        switch (error.Type)
        {
            // Deleted, or no longer shared: only the owner can change that, so it is neither retried with
            // backoff nor given up on, but checked again on its own, much longer interval.
            case ErrorType.NotFound or ErrorType.Forbidden:
                {
                    var gone = error.Type == ErrorType.NotFound;
                    source.MarkUnavailable(error.Message, now);

                    var recheckDays = (int)Math.Round(schedule.UnavailableRecheckInterval.TotalDays);
                    LogSourceUnavailable(logger, source.SourceType, source.NaturalKey, error.Code, error.Message,
                        source.ConsecutiveFailures, recheckDays);

                    // Still gone a whole recheck later, so a citation of it now leads nowhere. Only a deletion
                    // counts: a private document may be shared again, and its link still names its owner.
                    var removed = gone && source.IsConfirmedUnavailable && source.HoldsIndexedContent;
                    if (removed)
                    {
                        var points = await RemoveFromIndexAsync(source, cancellationToken).ConfigureAwait(false);
                        LogRemovedGone(logger, source.SourceType, source.NaturalKey, points, source.ConsecutiveFailures);
                    }

                    return Outcome.Unavailable(gone, removed);
                }

            // Understood and simply not ingestible — a listing page, an empty album, an export too
            // large in every form. Retrying it nightly would waste the whole run's budget.
            case ErrorType.Validation:
                source.MarkSkipped(error.Message, now);
                LogSourceSkipped(logger, source.SourceType, source.NaturalKey, error.Code, error.Message);
                return Outcome.Skipped(tooLarge: error.Code == SourceExtractionErrorCodes.ExportTooLarge);

            default:
                source.MarkFailed(error.Message, now);
                LogSourceFailed(logger, source.SourceType, source.NaturalKey, error.Code, error.Message,
                    source.ConsecutiveFailures);
                return Outcome.Failed;
        }
    }

    /// <summary>
    /// Removes the chunks of sources no catalogue has listed for the grace period.
    ///
    /// A sync tombstones rather than deletes, so a guide dropped from a library for a week keeps its
    /// chunks. Without this, though, it kept them for ever — answers went on citing guides the library
    /// had withdrawn, and only a successful re-index ever swept anything.
    /// </summary>
    /// <returns>How many sources had their chunks removed.</returns>
    private async Task<int> RemoveUnlistedSourcesAsync(
        string? sourceType,
        AiIngestionConfiguration settings,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (settings.RemovedSourceGraceDays <= 0)
        {
            return 0;
        }

        var unlisted = await sources.ReadRemovedWithIndexedContentAsync(
            now - TimeSpan.FromDays(settings.RemovedSourceGraceDays),
            sourceType,
            cancellationToken).ConfigureAwait(false);

        foreach (var source in unlisted)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var points = await RemoveFromIndexAsync(source, cancellationToken).ConfigureAwait(false);
            LogRemovedUnlisted(logger, source.SourceType, source.NaturalKey, points, settings.RemovedSourceGraceDays);
        }

        return unlisted.Count;
    }

    /// <summary>Removes every chunk of a source from the index, and records that it holds none.</summary>
    private async Task<int> RemoveFromIndexAsync(KnowledgeSource source, CancellationToken cancellationToken)
    {
        // A run id nothing was ever written under, so the sweep finds every point of the source stale.
        var removed = await knowledgeIndex
            .SweepAsync(source.SourceType, source.NaturalKey, Guid.NewGuid().ToString("N"), cancellationToken)
            .ConfigureAwait(false);

        source.MarkIndexedContentRemoved();
        return removed;
    }

    private async Task<Result<WriteResult>> WriteAsync(
        KnowledgeSource source,
        SourceDescriptor descriptor,
        IReadOnlyList<ExtractedChunk> chunks,
        string ingestRun,
        AiIngestionConfiguration settings,
        RunState run,
        CancellationToken cancellationToken)
    {
        // Dropped before the relay is asked to fetch them, let alone the provider to read them.
        chunks = DropUnusableImages(chunks);

        // Rewritten before anything else uses the URL, so the embedder and the eventual Discord embed
        // both point at the same fetchable image.
        chunks = await RelayImagesAsync(chunks, cancellationToken).ConfigureAwait(false);

        // Descriptions a vision model wrote for this document's pictures last time round. Each cost a
        // request, and the pictures have not changed, so a re-ingest keeps them rather than sweeping them
        // only for the describing run to buy them again. Read before the write replaces the payload.
        var kept = await ReadKeptCaptionsAsync(source, descriptor, chunks, cancellationToken).ConfigureAwait(false);

        var textInputs = chunks
            .Select(chunk => (EmbeddingInput)new TextEmbeddingInput(
                EmbeddingTextBuilder.Build(descriptor, chunk, kept.GetValueOrDefault(chunk.LocalKey)?.Text)))
            .ToList();

        if (!await TryReserveForInputsAsync(textInputs.Count, cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(BudgetExhaustedCode, "Indexing has used its share of today's AI allowance.");
        }

        var textVectors = await embedder.EmbedAsync(textInputs, cancellationToken).ConfigureAwait(false);

        if (textVectors.IsFailure
            && textVectors.Error.Code == EmbeddingErrorCodes.NotSent
            && run.TryClaimCircuitWait())
        {
            // The circuit is open, most likely from pictures failing a moment ago, and refuses everything
            // for its break, at once. Counted as failures, those refusals ended the run within a second
            // (2026-12-12: three sources in a row, the last two never sent). Waited out once a run: a
            // provider still failing after the break fails the next attempt for real, and that counts.
            LogWaitingForCircuit(logger, descriptor.SourceType, descriptor.NaturalKey, (int)CircuitWait.TotalSeconds);
            await Task.Delay(CircuitWait, timeProvider, cancellationToken).ConfigureAwait(false);

            // Spends the requests claimed above, which the refusal never sent.
            textVectors = await embedder.EmbedAsync(textInputs, cancellationToken).ConfigureAwait(false);
        }

        if (textVectors.IsFailure)
        {
            return textVectors.Error;
        }

        var images = await EmbedImagesAsync(chunks.Select(chunk => chunk.ImageUrl).OfType<string>(), settings, run, cancellationToken)
            .ConfigureAwait(false);

        NotePictureOutcome(images, run);

        var points = new List<KnowledgePoint>(chunks.Count);
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];

            // Written out rather than folded into the constructor call: an image chunk whose image
            // could not be embedded must carry no image vector at all, and that distinction is too
            // easy to lose in a conditional expression.
            ReadOnlyMemory<float>? imageVector = null;
            if (chunk.ImageUrl is { } imageUrl && images.Vectors.TryGetValue(imageUrl, out var embedded))
            {
                imageVector = embedded;
            }

            var caption = kept.GetValueOrDefault(chunk.LocalKey);

            points.Add(new KnowledgePoint(
                new KnowledgeChunk
                {
                    SourceType = descriptor.SourceType,
                    SourceKey = descriptor.NaturalKey,
                    LocalKey = chunk.LocalKey,
                    Kind = chunk.ImageUrl is null ? KnowledgeChunkKind.Text : KnowledgeChunkKind.Image,
                    Text = chunk.Text,
                    SourceUrl = BuildSourceUrl(descriptor, chunk),
                    ImageUrl = chunk.ImageUrl,
                    Title = descriptor.Title ?? source.Title,
                    Country = descriptor.Country,
                    SectionPath = chunk.SectionPath,
                    Author = descriptor.Author,
                    Priority = descriptor.Priority,
                    GeneratedCaption = caption?.Text,
                    CaptionVersion = caption?.Version ?? 0
                },
                textVectors.Value[index],
                imageVector));
        }

        await knowledgeIndex.UpsertAsync(points, ingestRun, cancellationToken).ConfigureAwait(false);

        return new WriteResult(points.Count, images.Vectors.Count, images.Deferred, images.RateLimited);
    }

    /// <summary>
    /// Embeds only the pictures an unchanged source still owes, onto the points already in the index.
    ///
    /// Writing the whole source again re-embedded every chunk's text for nothing — a request per 32
    /// chunks, and a guide of 467 chunks is fifteen — before even reaching the pictures. The index is
    /// asked which pictures lack a vector, since the registry only knows that some do. A picture refused
    /// for good before is among them and is refused again, which is what tells a lasting refusal from a
    /// passing one at no more than a request or two.
    /// </summary>
    private async Task<Outcome> BackfillImagesAsync(
        KnowledgeSource source,
        AiIngestionConfiguration settings,
        DateTimeOffset now,
        RunState run,
        CancellationToken cancellationToken)
    {
        var missing = await knowledgeIndex
            .ReadPicturesMissingVectorsAsync(source.SourceType, source.NaturalKey, cancellationToken)
            .ConfigureAwait(false);

        var images = await EmbedImagesAsync(missing.Select(picture => picture.ImageUrl), settings, run, cancellationToken)
            .ConfigureAwait(false);

        NotePictureOutcome(images, run);

        if (images.Vectors.Count == 0
            && images.ProviderFailure is { } failure
            && !images.OutOfBudget
            && !images.RateLimited)
        {
            // Nothing was written, for the provider's reasons alone: left as it was, like a source whose
            // text could not be embedded. Recorded as indexed, it reset the count of those, so on 2026-12-11
            // the run walked all 59 guides owed pictures with the provider down, reporting each one indexed.
            // It no longer counts towards stopping the run, though: pictures are paused instead, and the
            // run goes on with text, which on 2026-12-11 and 12 went through while every picture failed.
            LogEmbeddingFailed(logger, source.SourceType, source.NaturalKey, failure.Code, failure.Message);
            return Outcome.PicturesFailedBeforeWriting;
        }

        // Every point showing a picture gets its vector: a guide often illustrates several tips with one.
        var vectors = missing
            .Where(picture => images.Vectors.ContainsKey(picture.ImageUrl))
            .Select(picture => new PictureVector(picture.Id, images.Vectors[picture.ImageUrl]))
            .ToList();

        await knowledgeIndex.WriteImageVectorsAsync(vectors, cancellationToken).ConfigureAwait(false);

        source.MarkImagesBackfilled(images.Vectors.Count, now, images.Deferred);
        LogImagesBackfilled(logger, source.SourceType, source.NaturalKey, images.Vectors.Count,
            missing.Select(picture => picture.ImageUrl).Distinct(StringComparer.Ordinal).Count());

        // The allowance ran out part-way: every source after this one needs requests too.
        return images.OutOfBudget ? Outcome.OutOfBudget : Outcome.Ingested(0, images.RateLimited);
    }

    /// <summary>
    /// The descriptions already in the index for the pictures this write is about to replace, by the
    /// chunk's local key. Only a picture that still has the same picture keeps its description: one
    /// whose image changed under the same key would otherwise be described by the old picture's words.
    /// Empty when the source has never been indexed, which costs nothing but one read.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, GeneratedCaption>> ReadKeptCaptionsAsync(
        KnowledgeSource source,
        SourceDescriptor descriptor,
        IReadOnlyList<ExtractedChunk> chunks,
        CancellationToken cancellationToken)
    {
        if (!source.HoldsIndexedPictures || chunks.All(chunk => chunk.ImageUrl is null))
        {
            return new Dictionary<string, GeneratedCaption>(StringComparer.Ordinal);
        }

        var stored = await knowledgeIndex.ReadGeneratedCaptionsAsync(descriptor.SourceType, descriptor.NaturalKey, cancellationToken)
            .ConfigureAwait(false);

        if (stored.Count == 0)
        {
            return new Dictionary<string, GeneratedCaption>(StringComparer.Ordinal);
        }

        var byId = stored.ToDictionary(caption => caption.Id);
        var kept = new Dictionary<string, GeneratedCaption>(StringComparer.Ordinal);
        foreach (var chunk in chunks)
        {
            if (chunk.ImageUrl is null)
            {
                continue;
            }

            // The id the picture was written under, so the match is exact and never by text.
            var id = new KnowledgeChunk
            {
                SourceType = descriptor.SourceType,
                SourceKey = descriptor.NaturalKey,
                LocalKey = chunk.LocalKey,
                Kind = KnowledgeChunkKind.Image,
                Text = chunk.Text,
                SourceUrl = string.Empty
            }.PointId;

            // Relayed pictures are named by their content, so the same URL is the same picture.
            if (byId.TryGetValue(id, out var caption)
                && string.Equals(caption.ImageUrl, chunk.ImageUrl, StringComparison.Ordinal))
            {
                kept[chunk.LocalKey] = caption.Caption;
            }
        }

        return kept;
    }

    /// <summary>
    /// Keeps the text of chunks whose picture is in a format nothing downstream can read.
    ///
    /// The chunk stays indexed and searchable; only the image URL goes. Storing it would mean a
    /// citation pointing at something Discord cannot render, and sending it would fail the whole
    /// embedding request it travelled in — which is what a guide's vector illustrations did every
    /// night, costing the images batched alongside them and the requests spent finding the culprit.
    /// </summary>
    private IReadOnlyList<ExtractedChunk> DropUnusableImages(IReadOnlyList<ExtractedChunk> chunks)
    {
        static bool IsUnusable(ExtractedChunk chunk) =>
            chunk.ImageUrl is not null && !ImageFormats.CanEmbed(chunk.ImageUrl);

        var dropped = chunks.Count(IsUnusable);
        if (dropped == 0)
        {
            return chunks;
        }

        LogImagesUnusable(logger, dropped);

        return [.. chunks.Select(chunk => IsUnusable(chunk) ? chunk with { ImageUrl = null } : chunk)];
    }

    /// <summary>
    /// Replaces image URLs the AI provider cannot fetch with copies served from our own host.
    ///
    /// Resolved once per distinct URL, because a guide often illustrates several tips with the same
    /// picture and each copy would otherwise be downloaded again.
    /// </summary>
    private async Task<IReadOnlyList<ExtractedChunk>> RelayImagesAsync(
        IReadOnlyList<ExtractedChunk> chunks,
        CancellationToken cancellationToken)
    {
        if (!imageRelay.IsEnabled)
        {
            return chunks;
        }

        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var imageUrl in chunks.Select(chunk => chunk.ImageUrl).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            resolved[imageUrl] = await imageRelay.ResolveAsync(imageUrl, cancellationToken).ConfigureAwait(false);
        }

        return [.. chunks.Select(chunk => chunk.ImageUrl is { } url && resolved.TryGetValue(url, out var replacement)
            ? chunk with { ImageUrl = replacement }
            : chunk)];
    }

    /// <summary>
    /// Embeds a source's images in request-sized groups, keeping whatever succeeds.
    ///
    /// Images are embedded apart from text so that losing them costs image search, never the source.
    /// Each group stands alone, so one that fails costs its own images rather than every image after it.
    /// Relayed images travel inline, so the provider never has to fetch them back from this host.
    /// </summary>
    private async Task<ImageEmbeddingState> EmbedImagesAsync(
        IEnumerable<string> imageUrls,
        AiIngestionConfiguration settings,
        RunState run,
        CancellationToken cancellationToken)
    {
        var state = new ImageEmbeddingState();
        if (!settings.EmbedImages)
        {
            return state;
        }

        if (run.PicturesPaused)
        {
            // Given up on for this run: owed, so the source comes back for them, but not tried. Nothing
            // failed here, so no failure is recorded against this source.
            if (imageUrls.Any())
            {
                state.Postpone();
            }

            return state;
        }

        var openRouter = aiConfiguration.Value.OpenRouter;
        var maxInputs = Math.Max(1, openRouter.EmbeddingBatchSize);
        var maxBytes = Math.Max(1, openRouter.EmbeddingMaxRequestBytes);

        var group = new List<ImageInput>();
        var groupBytes = 0L;

        foreach (var imageUrl in imageUrls.Distinct(StringComparer.Ordinal))
        {
            var image = await PrepareImageAsync(imageUrl, cancellationToken).ConfigureAwait(false);

            // Bounded by bytes as well as count: inline pictures make a batch of thirty-two anywhere from
            // a few kilobytes to far more than the provider accepts in one request.
            if (group.Count > 0 && (group.Count == maxInputs || groupBytes + image.Size > maxBytes))
            {
                await EmbedImageGroupAsync(group, state, cancellationToken).ConfigureAwait(false);
                group = [];
                groupBytes = 0;

                if (state.MustStop)
                {
                    return state;
                }
            }

            group.Add(image);
            groupBytes += image.Size;
        }

        if (group.Count > 0)
        {
            await EmbedImageGroupAsync(group, state, cancellationToken).ConfigureAwait(false);
        }

        return state;
    }

    /// <summary>
    /// Gives up on pictures for the rest of the run once the provider fails them in a way the next source's
    /// would fail too, so the run goes on with text instead of stopping.
    ///
    /// That is either the open circuit refusing to send them, or the provider failing every picture of
    /// <c>AI:Ingestion:MaxConsecutiveEmbeddingFailures</c> sources in a row. Not one source alone: a guide
    /// whose pictures fail on their own would otherwise cost every later guide its pictures, and since an
    /// untouched source keeps its place at the front of the queue, it would do so on every run.
    /// </summary>
    private void NotePictureOutcome(ImageEmbeddingState images, RunState run)
    {
        if (run.PicturesPaused || images.OutOfBudget || images.RateLimited)
        {
            // Both of the latter end the run anyway.
            return;
        }

        if (images.Vectors.Count > 0)
        {
            run.PicturesEmbedded();
        }

        if (images.ProviderFailure is not { } failure)
        {
            return;
        }

        if (failure.Code == EmbeddingErrorCodes.NotSent
            || (images.Vectors.Count == 0 && run.PicturesFailed()))
        {
            run.PausePictures();
            LogPicturesPaused(logger, failure.Message);
        }
    }

    /// <summary>The image as the provider will receive it: inline when the relay holds a copy, by URL otherwise.</summary>
    private async Task<ImageInput> PrepareImageAsync(string imageUrl, CancellationToken cancellationToken)
    {
        var inline = await imageRelay.ReadAsDataUrlAsync(imageUrl, cancellationToken).ConfigureAwait(false);
        var sent = string.IsNullOrEmpty(inline) ? imageUrl : inline;

        return new ImageInput(imageUrl, new ImageEmbeddingInput(sent), sent.Length);
    }

    /// <summary>
    /// Embeds one group in one request, and decides what a failure is worth.
    ///
    /// A group the provider rejects is split in half until the image at fault is found: one dead picture
    /// would otherwise take its batch-mates down with it, and on every run, because a rejection recurs.
    /// Past a handful of rejections in one source it stops narrowing, since that reads as the provider
    /// refusing images in general, and narrowing that down one request at a time would spend the day's
    /// allowance learning nothing.
    /// </summary>
    private async Task EmbedImageGroupAsync(
        IReadOnlyList<ImageInput> group,
        ImageEmbeddingState state,
        CancellationToken cancellationToken)
    {
        if (state.MustStop)
        {
            return;
        }

        if (state.RejectingImagesInGeneral)
        {
            // Not deferred: see RejectImage.
            return;
        }

        if (!await TryReserveRequestsAsync(1, cancellationToken).ConfigureAwait(false))
        {
            LogImagesDeferred(logger, group.Count);
            state.StopForBudget();
            return;
        }

        var embedded = await embedder.EmbedAsync([.. group.Select(image => image.Input)], cancellationToken)
            .ConfigureAwait(false);

        if (embedded.IsSuccess)
        {
            for (var index = 0; index < group.Count; index++)
            {
                state.Vectors[group[index].Url] = embedded.Value[index];
            }

            return;
        }

        var error = embedded.Error;

        if (error.Code == EmbeddingErrorCodes.RateLimited)
        {
            LogImagesRateLimited(logger, group.Count);
            state.StopForRateLimit();
            return;
        }

        if (error.Code == EmbeddingErrorCodes.NotSent)
        {
            // The circuit is open: every further group would be refused unsent all the same, at once, and
            // each would still claim its request from the day's allowance. 2026-12-11: about 210 such
            // claims while the run walked 59 guides' pictures, out of 264 counted that day.
            LogImagesNotSent(logger, group.Count, error.Message);
            state.StopForProvider(error);
            return;
        }

        if (error.Code != EmbeddingErrorCodes.Rejected)
        {
            // About the moment, not the images: they go back in the queue for the next run. The groups
            // after it are still tried, since one batch can fail on its own — a timeout, say — and a
            // provider that is really down soon opens the circuit, which stops the source above.
            LogImageGroupFailed(logger, group.Count, error.Message);
            state.Defer(error);
            return;
        }

        if (group.Count > 1)
        {
            // The provider names the URL it refused, so usually no narrowing is needed at all: drop
            // what it named and re-send the rest in one request. Halving costs a request per level,
            // and every one of them comes out of the same daily allowance the guides are indexed with.
            var named = ReadNamedImages(group, error.Message);
            if (named.Count > 0)
            {
                foreach (var image in named)
                {
                    RejectImage(image, error, state);
                }

                // Re-entered rather than continued inline, so a rejection that has just been judged
                // general stops here on the guard at the top instead of spending another request.
                await EmbedImageGroupAsync([.. group.Except(named)], state, cancellationToken).ConfigureAwait(false);
                return;
            }

            var half = group.Count / 2;
            await EmbedImageGroupAsync([.. group.Take(half)], state, cancellationToken).ConfigureAwait(false);
            await EmbedImageGroupAsync([.. group.Skip(half)], state, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Found it, by narrowing or by name.
        RejectImage(group[0], error, state);
    }

    /// <summary>
    /// The images of this group the provider's own message names, and never all of them — a message
    /// naming every image says the request was refused rather than a picture in it, and dropping the
    /// lot on that reading would silently cost a source all its images.
    ///
    /// Matched without the query string: the message is truncated to keep a failure reason readable,
    /// and a cache-busting <c>?v=…</c> is the first thing to be cut off.
    /// </summary>
    private static IReadOnlyList<ImageInput> ReadNamedImages(IReadOnlyList<ImageInput> group, string message)
    {
        var named = group
            .Where(image => message.Contains(UrlWithoutQuery(image.Url), StringComparison.Ordinal))
            .ToList();

        return named.Count == group.Count ? [] : named;
    }

    private static string UrlWithoutQuery(string url)
    {
        var query = url.IndexOf('?', StringComparison.Ordinal);
        return query < 0 ? url : url[..query];
    }

    /// <summary>
    /// Records one image as refused for good — indexed without its picture, and not retried, because
    /// it would be refused the same way. Past a handful in one source it stops counting them
    /// individually: that reads as the provider refusing images in general, and narrowing that down
    /// one request at a time would spend the day's allowance learning nothing.
    ///
    /// Pictures left untried then are not deferred either. A refusal is the provider's verdict, and it
    /// gives the same one tomorrow: deferring made the source due again at once, so the same guides were
    /// re-indexed and refused on every run — 58 PlonkIt guides whose WebP pictures took about 800 of
    /// the day's requests for five days running, leaving new sources a few dozen. They are tried again
    /// when the source next comes due by its schedule, or sooner with <c>/ai source-retry</c>.
    /// </summary>
    private void RejectImage(ImageInput image, Error error, ImageEmbeddingState state)
    {
        if (++state.IsolatedRejections > MaxIsolatedImageRejections)
        {
            LogImagesRejectedInGeneral(logger, MaxIsolatedImageRejections, error.Message);
            state.RejectingImagesInGeneral = true;
            return;
        }

        LogImageRejected(logger, image.Url, error.Message);
    }

    /// <summary>Claims what embedding these inputs will cost, before spending it.</summary>
    private Task<bool> TryReserveForInputsAsync(int inputCount, CancellationToken cancellationToken)
    {
        var batchSize = Math.Max(1, aiConfiguration.Value.OpenRouter.EmbeddingBatchSize);
        return TryReserveRequestsAsync((int)Math.Ceiling(inputCount / (double)batchSize), cancellationToken);
    }

    private async Task<bool> TryReserveRequestsAsync(int requests, CancellationToken cancellationToken) =>
        await budget.TryReserveRequestsAsync(
            DateOnly.FromDateTime(DateTime.UtcNow),
            requests,
            ReadIngestionDailyCap(),
            cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Indexing claims against a fraction of the day's allowance rather than all of it.
    ///
    /// Both indexing and answering increment the same daily counter, so passing a lower ceiling here
    /// is what reserves the remainder for questions: once the counter passes this share, indexing
    /// stops while answering carries on up to the full allowance. It also means indexing yields when
    /// people have already been asking questions, rather than the other way round.
    /// </summary>
    private int ReadIngestionDailyCap()
    {
        var percent = Math.Clamp(ingestionConfiguration.Value.MaxDailyBudgetPercent, 1, 100);

        // At least one request, or a small allowance combined with a small share would stall
        // indexing entirely rather than merely slowing it.
        return Math.Max(1, aiConfiguration.Value.OpenRouter.DailyRequestBudget * percent / 100);
    }

    private static string BuildSourceUrl(SourceDescriptor descriptor, ExtractedChunk chunk) =>
        string.IsNullOrWhiteSpace(chunk.Anchor)
            ? descriptor.Url.ToString()
            : $"{descriptor.Url}#{chunk.Anchor}";

    /// <summary>
    /// Hash of the chunked content, so an unchanged source costs nothing to re-check. Fields are
    /// joined with a unit separator so content containing the delimiter cannot forge a match.
    /// </summary>
    private static string ComputeHash(IReadOnlyList<ExtractedChunk> chunks)
    {
        var builder = new StringBuilder();

        // The recipe used to build the embedding text is part of what is stored, so changing it must
        // invalidate the hash. Otherwise an improvement to the header would never reach anything
        // already indexed: the chunk text is unchanged, so every source would be judged unchanged.
        builder.Append(EmbeddingTextBuilder.RecipeVersion).Append(FieldSeparator);

        foreach (var chunk in chunks)
        {
            builder.Append(chunk.LocalKey).Append(FieldSeparator)
                .Append(chunk.Text).Append(FieldSeparator)
                .Append(chunk.ImageUrl).Append(FieldSeparator);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private const char FieldSeparator = '\u001F';

    private const string BudgetExhaustedCode = "ai.budget_exhausted";

    /// <summary>
    /// Rejected images tolerated in one source before rejection is taken to mean the provider is refusing
    /// images in general rather than a few broken ones.
    /// </summary>
    private const int MaxIsolatedImageRejections = 3;

    /// <summary>
    /// How long a run waits for the OpenRouter circuit to let requests through again: its break, and a few
    /// seconds more so the request after it is the half-open circuit's trial rather than another refusal.
    /// </summary>
    private static readonly TimeSpan CircuitWait = OpenRouterConfiguration.CircuitBreakDuration + TimeSpan.FromSeconds(5);

    /// <summary>What one run has learnt about the embedding provider, which outlives any one source.</summary>
    private sealed class RunState(int maxPictureFailures)
    {
        private int _pictureFailuresInARow;
        private bool _waitedForCircuit;

        /// <summary>The run has given up on pictures: what is left is indexed as text, its pictures owed.</summary>
        public bool PicturesPaused { get; private set; }

        public void PausePictures() => PicturesPaused = true;

        /// <summary>A source got pictures embedded, so the provider is taking them.</summary>
        public void PicturesEmbedded() => _pictureFailuresInARow = 0;

        /// <summary>The provider failed every picture of a source; true once that has happened enough in a row.</summary>
        public bool PicturesFailed() => ++_pictureFailuresInARow >= maxPictureFailures;

        /// <summary>True the first time a run asks, so the open circuit is waited out once a run at most.</summary>
        public bool TryClaimCircuitWait()
        {
            if (_waitedForCircuit)
            {
                return false;
            }

            _waitedForCircuit = true;
            return true;
        }
    }

    private sealed record WriteResult(int ChunkCount, int ImageCount, bool ImagesDeferred, bool RateLimited);

    /// <param name="Url">The image as stored in the index — never the inline form, which is only for sending.</param>
    /// <param name="Size">Characters the input adds to a request body, which for an inline image is its base64.</param>
    private sealed record ImageInput(string Url, EmbeddingInput Input, long Size);

    private sealed class ImageEmbeddingState
    {
        public Dictionary<string, ReadOnlyMemory<float>> Vectors { get; } = new(StringComparer.Ordinal);

        /// <summary>Some images are still owed for a reason that may not recur, so the source comes back for them.</summary>
        public bool Deferred { get; private set; }

        public bool RateLimited { get; private set; }

        /// <summary>No further request is worth making for this source this run.</summary>
        public bool MustStop { get; private set; }

        public int IsolatedRejections { get; set; }

        public bool RejectingImagesInGeneral { get; set; }

        /// <summary>The last failure on the provider's side — unreachable, overloaded, not sent — if any.</summary>
        public Error? ProviderFailure { get; private set; }

        /// <summary>Pictures not tried at all, because the run has given up on them; they stay owed.</summary>
        public void Postpone() => Deferred = true;

        /// <summary>A group failed on the provider's side; the groups after it are still tried.</summary>
        public void Defer(Error failure)
        {
            Deferred = true;
            ProviderFailure = failure;
        }

        /// <summary>A group failed on the provider's side in a way every group after it would too.</summary>
        public void StopForProvider(Error failure)
        {
            Defer(failure);
            MustStop = true;
        }

        /// <summary>The day's allowance ran out before every picture was embedded.</summary>
        public bool OutOfBudget { get; private set; }

        public void StopForBudget()
        {
            Deferred = true;
            MustStop = true;
            OutOfBudget = true;
        }

        public void StopForRateLimit()
        {
            Deferred = true;
            RateLimited = true;
            MustStop = true;
        }
    }

    /// <summary>Codes for the run's own verdicts, so every logged verdict carries one like the extractors' do.</summary>
    private const string NoExtractorCode = "ai.no_extractor";

    private const string NoContentCode = "ai.no_indexable_content";

    private const string DegradedCode = "ai.export_degraded";

    private enum OutcomeKind
    {
        Ingested,
        Unchanged,
        Failed,
        Skipped,
        Unavailable,
        OutOfBudget,

        /// <summary>Refused by the provider before anything was written; the source is left as it was.</summary>
        RateLimitedBeforeWriting,

        /// <summary>Its host refused the request; the source is left as it was.</summary>
        HostRefused,

        /// <summary>The embedding provider failed on its side before anything was written; the source is left as it was.</summary>
        EmbeddingFailedBeforeWriting,

        /// <summary>Passed over unfetched: due only for its pictures, which the run has given up on. Left as it was.</summary>
        PicturesPostponed
    }

    /// <param name="Gone">For an unavailable source, whether it was deleted rather than unshared.</param>
    /// <param name="TooLarge">For a skipped source, whether every export of it was too large.</param>
    /// <param name="Removed">Whether the source's chunks were removed from the index.</param>
    /// <param name="EmbedderFailed">
    /// Whether the source's text could not be embedded for the provider's own reasons, so nothing was
    /// written; such sources in a row stop the run. Pictures never count: a failed group in a source
    /// otherwise written leaves those pictures owed (see
    /// <see cref="IngestKnowledgeSourcesHandler.EmbedImageGroupAsync"/>), and an unchanged source owed only
    /// pictures, none of which could be embedded, is left as it was while the run pauses pictures
    /// (see <see cref="IngestKnowledgeSourcesHandler.NotePictureOutcome"/>) and goes on with text.
    /// </param>
    private readonly record struct Outcome(
        OutcomeKind Kind,
        int ChunkCount = 0,
        bool RateLimited = false,
        bool Gone = false,
        bool TooLarge = false,
        bool Removed = false,
        bool EmbedderFailed = false)
    {
        public static Outcome Ingested(int chunkCount, bool rateLimited) =>
            new(OutcomeKind.Ingested, chunkCount, rateLimited);

        public static Outcome Skipped(bool tooLarge) => new(OutcomeKind.Skipped, TooLarge: tooLarge);

        public static Outcome Unavailable(bool gone, bool removed) =>
            new(OutcomeKind.Unavailable, Gone: gone, Removed: removed);

        public static readonly Outcome Unchanged = new(OutcomeKind.Unchanged);
        public static readonly Outcome Failed = new(OutcomeKind.Failed);
        public static readonly Outcome OutOfBudget = new(OutcomeKind.OutOfBudget);
        public static readonly Outcome RateLimitedBeforeWriting = new(OutcomeKind.RateLimitedBeforeWriting, RateLimited: true);
        public static readonly Outcome HostRefused = new(OutcomeKind.HostRefused);
        public static readonly Outcome EmbeddingFailedBeforeWriting = new(OutcomeKind.EmbeddingFailedBeforeWriting, EmbedderFailed: true);

        /// <summary>Left as it was because none of the pictures it owed could be embedded; reported, never stopping the run.</summary>
        public static readonly Outcome PicturesFailedBeforeWriting = new(OutcomeKind.EmbeddingFailedBeforeWriting);

        public static readonly Outcome PicturesPostponed = new(OutcomeKind.PicturesPostponed);
    }

    private sealed class Counters
    {
        public int Attempted { get; private set; }

        private int Ingested { get; set; }
        private int Unchanged { get; set; }
        private int Failed { get; set; }
        private int Skipped { get; set; }
        private int TooLarge { get; set; }
        private int Gone { get; set; }
        private int NotPublic { get; set; }
        private int HostRefused { get; set; }
        private int Removed { get; set; }
        private int Chunks { get; set; }
        private bool BudgetExhausted { get; set; }
        private bool RateLimited { get; set; }
        private int EmbeddingFailed { get; set; }
        private bool EmbedderUnavailable { get; set; }
        private bool PicturesPaused { get; set; }
        private int PicturesPostponed { get; set; }

        public void StopForEmbedder() => EmbedderUnavailable = true;

        public void PausePictures() => PicturesPaused = true;

        public void Apply(Outcome outcome)
        {
            RateLimited = RateLimited || outcome.RateLimited;

            switch (outcome.Kind)
            {
                case OutcomeKind.OutOfBudget:
                    BudgetExhausted = true;
                    return;

                // Neither was really attempted: the provider or the host refused before anything happened.
                case OutcomeKind.RateLimitedBeforeWriting:
                    return;

                case OutcomeKind.HostRefused:
                    HostRefused++;
                    return;

                case OutcomeKind.EmbeddingFailedBeforeWriting:
                    EmbeddingFailed++;
                    return;

                case OutcomeKind.PicturesPostponed:
                    PicturesPostponed++;
                    return;
            }

            Attempted++;

            if (outcome.Removed)
            {
                Removed++;
            }

            switch (outcome.Kind)
            {
                case OutcomeKind.Ingested:
                    Ingested++;
                    Chunks += outcome.ChunkCount;
                    break;
                case OutcomeKind.Unchanged:
                    Unchanged++;
                    break;
                case OutcomeKind.Failed:
                    Failed++;
                    break;
                case OutcomeKind.Skipped:
                    Skipped++;
                    TooLarge += outcome.TooLarge ? 1 : 0;
                    break;
                case OutcomeKind.Unavailable when outcome.Gone:
                    Gone++;
                    break;
                case OutcomeKind.Unavailable:
                    NotPublic++;
                    break;
            }
        }

        /// <summary>Sources removed from the index outside any attempt, because no catalogue lists them.</summary>
        public void AddRemoved(int count) => Removed += count;

        public IngestionReport ToReport() =>
            new(Attempted, Ingested, Unchanged, Failed, Skipped, Chunks, BudgetExhausted, RateLimited,
                Gone, NotPublic, TooLarge, HostRefused, Removed, EmbeddingFailed, EmbedderUnavailable,
                PicturesPaused, PicturesPostponed);
    }

    [LoggerMessage(LogLevel.Information, "Indexed {SourceType}:{NaturalKey} - {ChunkCount} chunk(s), {ImageCount} image(s).")]
    static partial void LogIngested(ILogger logger, string sourceType, string naturalKey, int chunkCount, int imageCount);

    [LoggerMessage(LogLevel.Warning,
        "Could not index {SourceType}:{NaturalKey} ({Code}): {Reason} Failure {Failures} in a row; retried with backoff.")]
    static partial void LogSourceFailed(
        ILogger logger, string sourceType, string naturalKey, string code, string reason, int failures);

    [LoggerMessage(LogLevel.Warning,
        "Skipped {SourceType}:{NaturalKey} ({Code}): {Reason} Not retried unless an admin asks with /ai source-retry.")]
    static partial void LogSourceSkipped(ILogger logger, string sourceType, string naturalKey, string code, string reason);

    [LoggerMessage(LogLevel.Information,
        "Embedded {Embedded} of the {Missing} picture(s) {SourceType}:{NaturalKey} still owed; its text is unchanged and was not embedded again.")]
    static partial void LogImagesBackfilled(ILogger logger, string sourceType, string naturalKey, int embedded, int missing);

    [LoggerMessage(LogLevel.Warning,
        "{SourceType}:{NaturalKey} is unavailable ({Code}): {Reason} Check {Checks} in a row; checked again in {RecheckDays} day(s).")]
    static partial void LogSourceUnavailable(
        ILogger logger, string sourceType, string naturalKey, string code, string reason, int checks, int recheckDays);

    [LoggerMessage(LogLevel.Warning,
        "Removed {Points} point(s) of {SourceType}:{NaturalKey} from the index: it was still gone after {Checks} checks.")]
    static partial void LogRemovedGone(ILogger logger, string sourceType, string naturalKey, int points, int checks);

    [LoggerMessage(LogLevel.Warning,
        "Removed {Points} point(s) of {SourceType}:{NaturalKey} from the index: no catalogue has listed it for {GraceDays} day(s).")]
    static partial void LogRemovedUnlisted(ILogger logger, string sourceType, string naturalKey, int points, int graceDays);

    [LoggerMessage(LogLevel.Warning,
        "{Host} refused the request for {SourceType}:{NaturalKey}; leaving its sources for a later run ({Reason}).")]
    static partial void LogHostRefused(ILogger logger, string host, string sourceType, string naturalKey, string reason);

    [LoggerMessage(LogLevel.Information,
        "Indexed {ImageCount} chunk(s) without their picture: the format is one the AI provider cannot read.")]
    static partial void LogImagesUnusable(ILogger logger, int imageCount);

    [LoggerMessage(LogLevel.Warning, "Could not embed {ImageCount} image(s) this run; they will be retried ({Reason}).")]
    static partial void LogImageGroupFailed(ILogger logger, int imageCount, string reason);

    [LoggerMessage(LogLevel.Warning,
        "Could not send {ImageCount} image(s) to the embedding provider ({Reason}); this source's remaining pictures wait for a later run too.")]
    static partial void LogImagesNotSent(ILogger logger, int imageCount, string reason);

    [LoggerMessage(LogLevel.Warning, "Indexing without an image the embedding provider rejected: {ImageUrl} ({Reason})")]
    static partial void LogImageRejected(ILogger logger, string imageUrl, string reason);

    [LoggerMessage(LogLevel.Warning,
        "The embedding provider rejected more than {Limit} image(s) in one source; indexing the rest without their pictures until the source is next due ({Reason}).")]
    static partial void LogImagesRejectedInGeneral(ILogger logger, int limit, string reason);

    [LoggerMessage(LogLevel.Warning,
        "Still rate-limited after waiting out the provider's window; postponed {ImageCount} image(s) to a later run.")]
    static partial void LogImagesRateLimited(ILogger logger, int imageCount);

    [LoggerMessage(LogLevel.Information, "Postponed {ImageCount} image(s) until the allowance resets.")]
    static partial void LogImagesDeferred(ILogger logger, int imageCount);

    [LoggerMessage(LogLevel.Warning,
        "Stopping ingestion after {Attempted} source(s): the AI provider is still rate-limiting after its window was waited out.")]
    static partial void LogRateLimited(ILogger logger, int attempted);

    [LoggerMessage(LogLevel.Warning,
        "Could not embed {SourceType}:{NaturalKey} ({Code}): {Reason} The provider's trouble, not the source's; left as it was for a later run.")]
    static partial void LogEmbeddingFailed(ILogger logger, string sourceType, string naturalKey, string code, string reason);

    [LoggerMessage(LogLevel.Warning,
        "Stopping ingestion after {Attempted} source(s): embedding failed on the provider's side for {Failures} source(s) in a row (AI:Ingestion:MaxConsecutiveEmbeddingFailures).")]
    static partial void LogEmbedderUnavailable(ILogger logger, int failures, int attempted);

    [LoggerMessage(LogLevel.Information,
        "Stopping ingestion after {Attempted} source(s): indexing has used its share of today's AI allowance.")]
    static partial void LogBudgetExhausted(ILogger logger, int attempted);

    [LoggerMessage(LogLevel.Warning,
        "Indexing the rest of this run without pictures, which stay owed: the embedding provider is failing them ({Reason}).")]
    static partial void LogPicturesPaused(ILogger logger, string reason);

    [LoggerMessage(LogLevel.Information,
        "The embedding provider's circuit is open; waiting {Seconds} s before sending {SourceType}/{NaturalKey}'s text again.")]
    static partial void LogWaitingForCircuit(ILogger logger, string sourceType, string naturalKey, int seconds);
}
