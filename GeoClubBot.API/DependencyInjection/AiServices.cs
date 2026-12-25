using System.Net.Http.Headers;
using System.Threading.RateLimiting;
using Configuration;
using Constants;
using GeoClubBot.Discord.Services;
using GeoClubBot.Services;
using Infrastructure.OutputAdapters.AI;
using Infrastructure.OutputAdapters.AI.Extractors;
using Infrastructure.OutputAdapters.AI.Gbif;
using Infrastructure.OutputAdapters.AI.GeoNn;
using Infrastructure.OutputAdapters.AI.ImageRelay;
using Infrastructure.OutputAdapters.AI.OpenRouter;
using Infrastructure.OutputAdapters.AI.PlantNet;
using Infrastructure.OutputAdapters.AI.Regions;
using Infrastructure.OutputAdapters.AI.StreetView;
using Infrastructure.OutputAdapters.Http;
using Infrastructure.OutputAdapters.Scheduling;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Qdrant.Client;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.AI.Ingestion;
using UseCases.OutputPorts.Discord;
using UseCases.UseCases.AI.ClueOfTheDay;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Ingestion;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Retrieval;
using UseCases.UseCases.AI.Review;
using UseCases.UseCases.AI.StreetView;
using UseCases.UseCases.AI.Tools;

namespace GeoClubBot.DependencyInjection;

public static class AiServices
{
    public static void AddAiServicesIfConfigured(this IServiceCollection services, IConfiguration configuration)
    {
        var aiConfig = configuration.GetSection(AiConfiguration.SectionName).Get<AiConfiguration>() ?? new AiConfiguration();

        var ingestionConfig = configuration.GetSection(AiIngestionConfiguration.SectionName)
            .Get<AiIngestionConfiguration>() ?? new AiIngestionConfiguration();

        // Registered even when the feature is off. MediatR's assembly scan picks up every handler in
        // the Application assembly unconditionally, so the container must be able to construct the
        // AI handlers' dependencies or service-descriptor validation fails at start-up. Nothing here
        // performs I/O until it is called, and the listener below is only added when AI is enabled.
        services.AddOpenRouterServices(aiConfig);
        services.AddKnowledgeIndex(configuration, aiConfig);
        services.AddSourceExtractors(ingestionConfig);
        services.AddAnswerTools(configuration);

        if (!aiConfig.Active)
        {
            return;
        }

        services.AddHostedService<AiConversationGateway>();

        // Verdicts on those answers. Registered inside the same gate, so it disappears with the
        // feature rather than listening to every reaction in the guild for nothing.
        services.AddHostedService<AiFeedbackReactionListener>();
    }

    /// <summary>
    /// Chat generation and embeddings via OpenRouter, with the chat model chosen automatically from
    /// whatever is free today rather than pinned in configuration.
    /// </summary>
    private static void AddOpenRouterServices(this IServiceCollection services, AiConfiguration aiConfig)
    {
        var openRouter = aiConfig.OpenRouter;
        var attemptTimeout = TimeSpan.FromSeconds(aiConfig.RequestTimeoutSeconds);
        var responseTimeout = TimeSpan.FromSeconds(Math.Max(1, aiConfig.ResponseTimeoutSeconds));

        // One limiter for both clients below: the budget is the key's, whichever pipeline a request takes.
        services.AddKeyedSingleton(
            RefitChatModelClient.HttpClientName,
            (_, _) => ResiliencePipelines.CreateOpenRouterRateLimiter(openRouter.PerMinuteRequestBudget));

        void ConfigureClient(HttpClient client)
        {
            client.BaseAddress = new Uri(openRouter.BaseUrl);

            // The whole call: queueing for a token, waiting out a rate-limit window, the retry after
            // it, and reading the response. Each attempt is bounded separately, inside the pipeline,
            // and the response's body by the handler added first below.
            client.Timeout = TimeSpan.FromSeconds(Math.Max(aiConfig.OverallTimeoutSeconds, aiConfig.RequestTimeoutSeconds));

            if (!string.IsNullOrWhiteSpace(openRouter.ApiKey))
            {
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", openRouter.ApiKey);
            }

            // Optional attribution headers; OpenRouter surfaces them on their public leaderboards.
            if (!string.IsNullOrWhiteSpace(openRouter.SiteUrl))
            {
                client.DefaultRequestHeaders.Add("HTTP-Referer", openRouter.SiteUrl);
            }

            client.DefaultRequestHeaders.Add("X-Title", openRouter.AppName);
        }

        services.AddHttpClient(RefitChatModelClient.HttpClientName, ConfigureClient)
            // Outermost: a body that stalls after its headers is cut off while the client's overall
            // timeout still counts, and the pipeline's retry never sends the request again for it.
            .AddHttpMessageHandler(() => new ResponseBodyDeadlineHandler(responseTimeout))
            .AddHttpMessageHandler(() => new ResilienceRejectionHandler())
            .AddResilienceHandler(
                "OpenRouterResiliencePipeline",
                (builder, context) => ResiliencePipelines.AddOpenRouterResiliencePipeline(
                    builder,
                    context.ServiceProvider.GetRequiredKeyedService<RateLimiter>(RefitChatModelClient.HttpClientName),
                    attemptTimeout));

        // Provider health reads, kept out of the chat pipeline's retry and circuit breaker: see
        // ResiliencePipelines.AddOpenRouterHealthResiliencePipeline.
        services.AddHttpClient(RefitChatModelClient.HealthHttpClientName, ConfigureClient)
            .AddHttpMessageHandler(() => new ResponseBodyDeadlineHandler(responseTimeout))
            .AddHttpMessageHandler(() => new ResilienceRejectionHandler())
            .AddResilienceHandler(
                "OpenRouterHealthResiliencePipeline",
                (builder, context) => ResiliencePipelines.AddOpenRouterHealthResiliencePipeline(
                    builder,
                    context.ServiceProvider.GetRequiredKeyedService<RateLimiter>(RefitChatModelClient.HttpClientName),
                    attemptTimeout));

        // The system clock keeps the catalog's failure-decay logic swappable in tests without a new
        // dependency. AddClubBotServices registers it too; whichever runs first wins.
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IChatModelClient, RefitChatModelClient>();

        // Singleton: the roster is process-wide state, and the failure tracker only demotes a flaky
        // model usefully once penalties accumulate across turns.
        services.AddSingleton<IChatModelCatalog, ChatModelCatalog>();

        // Embeddings share the chat client's HTTP pipeline, so they inherit its auth and rate limiter.
        // The model can change while the bot runs (#503), so the embedder and the knowledge index share
        // one selector. Registered by factory: the embedder has a shorter constructor for the probe.
        services.AddSingleton<EmbeddingModelSelector>();
        services.AddSingleton<IEmbedder>(provider => new OpenRouterEmbedder(
            provider.GetRequiredService<IHttpClientFactory>(),
            provider.GetRequiredService<IOptions<AiConfiguration>>(),
            provider.GetRequiredService<EmbeddingModelSelector>(),
            provider.GetRequiredService<ILogger<OpenRouterEmbedder>>()));
    }

    /// <summary>
    /// The tools the answering model may call, and the loop that runs them. Registered unconditionally
    /// with the chat services, because the answer's handler needs them whether or not the feature is on.
    /// </summary>
    private static void AddAnswerTools(this IServiceCollection services, IConfiguration configuration)
    {
        var tools = configuration.GetSection(AiToolsConfiguration.SectionName).Get<AiToolsConfiguration>()
                    ?? new AiToolsConfiguration();
        var attemptTimeout = TimeSpan.FromSeconds(tools.SpeciesRange.RequestTimeoutSeconds);

        services.AddHttpClient(GbifSpeciesRangeReader.HttpClientName, client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
                // Both attempts and the pause between them.
                client.Timeout = attemptTimeout * 2 + TimeSpan.FromSeconds(1);
            })
            // Two timed-out attempts end in Polly's own exception, which the reader — like every adapter
            // calling HttpClient directly — does not catch: it reports "unreachable", and never throws.
            .AddHttpMessageHandler(() => new ResilienceRejectionHandler())
            .AddResilienceHandler(
                "GbifResiliencePipeline",
                builder => ResiliencePipelines.AddGbifResiliencePipeline(builder, attemptTimeout));

        // Singletons for their caches, which are worth keeping across questions. The map shares the
        // reader's client: its tiles come from GBIF too, and one retry suits a tile as it suits a count.
        services.AddSingleton<ISpeciesRangeReader, GbifSpeciesRangeReader>();
        services.AddSingleton<ISpeciesRangeMap, GbifSpeciesRangeMap>();
        services.AddSingleton<AnswerToolbox>();
        services.AddSingleton<PlantRangeLookAhead>();

        // Pl@ntNet: the screenshot is downloaded from Discord and posted as a file, on one client with
        // one attempt per call. Nothing is sent without a key; the adapter checks before it is asked.
        var plantTimeout = TimeSpan.FromSeconds(tools.PlantIdentification.RequestTimeoutSeconds);
        services.AddHttpClient(PlantNetPlantIdentifier.HttpClientName, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
            client.Timeout = plantTimeout;
        });
        services.AddSingleton<IPlantIdentifier, PlantNetPlantIdentifier>();
        services.AddSingleton<PlantIdentificationLookAhead>();

        // Where a screenshot was taken weighs its plant's candidates: GBIF's records there (the range
        // reader's client), and the towns a member names (GeoNames, downloaded once, like the boundaries).
        services.AddSingleton<IPlantRecordCounter, GbifPlantRecordCounter>();
        services.AddHttpClient(GeoNamesPlaceDirectory.HttpClientName, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
            client.Timeout = TimeSpan.FromSeconds(tools.PlantIdentification.Location.DownloadTimeoutSeconds + 5);
        });
        services.AddSingleton<GeoNamesPlaceDirectory>();
        services.AddSingleton<IPlaceDirectory>(provider => provider.GetRequiredService<GeoNamesPlaceDirectory>());
        services.AddSingleton<KnownPlaceDirectory>();

        // Natural Earth's admin-1 boundaries, downloaded once (about 40 MB) and read on a background
        // task; the map's tiles come from GBIF on its client. One instance serves names and outlines.
        services.AddHttpClient(NaturalEarthRegionBoundaries.HttpClientName, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
            client.Timeout = TimeSpan.FromSeconds(tools.RegionMap.DownloadTimeoutSeconds + 5);
        });
        services.AddSingleton<NaturalEarthRegionBoundaries>();
        services.AddSingleton<IRegionBoundaries>(provider => provider.GetRequiredService<NaturalEarthRegionBoundaries>());
        services.AddSingleton<IRegionMapDrawer, RegionMapDrawer>();
        services.AddSingleton<RegionLocator>();
        services.AddHostedService<RegionBoundariesWarmup>();

        // GeoNN reads a reviewed round's panorama, on a GPU machine of the maintainer's; asked only once
        // AI:RoundReview:StreetViewGuesser:BaseUrl names it. Each call carries its own deadline.
        services.AddHttpClient(GeoNnStreetViewGuesser.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<IStreetViewGuesser, GeoNnStreetViewGuesser>();

        // A round's panorama, read as the game showed it from Google's free thumbnail endpoint, which
        // answers 403 to anything that does not look like a browser; and Maps short links, followed one
        // checked hop at a time (#480).
        services.AddHttpClient(GoogleStreetViewImagery.HttpClientName, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(GoogleStreetViewImagery.BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddSingleton<IStreetViewImagery, GoogleStreetViewImagery>();
        services.AddHttpClient(GoogleMapsLinkResolver.HttpClientName, client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd(GoogleStreetViewImagery.BrowserUserAgent);
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<IMapsLinkResolver, GoogleMapsLinkResolver>();

        // The clue of the day posts into a channel of its own through the same rendering and uploads as an answer.
        services.AddSingleton<IAiChannelPublisher, DiscordAiChannelPublisher>();
        services.AddSingleton<IAiPrivateAnswerPublisher, DiscordAiPrivateAnswerPublisher>();
        // The quiz's vision rating, shared by the nightly run and a quiz that rates on the spot (#491);
        // scoped, like the budget and quiz repositories it writes through.
        services.AddScoped<QuizPictureRater>();
        // Maps set over a photo's edge, found by the margin they leave, without a model (#625).
        services.AddSingleton<IInsetMapDetector, SkiaInsetMapDetector>();
        services.AddScoped<QuizPictureDraw>();
        // Whether a quiz series may be running (#576), so its five-second job reads the database only then.
        services.AddSingleton<QuizSeriesActivity>();
        // When the daily question is posted and revealed (#577), read from the job's own schedule keys.
        services.AddSingleton<IQuizDailySchedule, CronQuizDailySchedule>();
        // The 2×2 picture of a "which one is from X" question (#580).
        services.AddSingleton<IQuizPictureComposer, SkiaQuizPictureComposer>();
        services.AddScoped<QuizLookAlikeQuestion>();

        // Scoped, like the budget repository it claims requests through.
        services.AddScoped<AiAnswerLoop>();
        services.AddSingleton<RoundClueFinder>();
        services.AddScoped<ClueSightCheck>();
        services.AddScoped<StreetViewLinkLookAhead>();
    }

    /// <summary>
    /// Extractors that read third-party guide content, plus the registry that picks between them.
    /// Adding a source family is one extractor class and one line here.
    /// </summary>
    private static void AddSourceExtractors(this IServiceCollection services, AiIngestionConfiguration ingestionConfig)
    {
        // The whole fetch: queueing behind the politeness limiter, the attempts, and the backoff
        // between them. Each attempt is bounded separately, inside the pipeline — one client timeout
        // doing both jobs is what abandoned a slow Google Docs export before its first try was over.
        var overallTimeout = TimeSpan.FromSeconds(
            Math.Max(ingestionConfig.SourceOverallTimeoutSeconds, ingestionConfig.SourceRequestTimeoutSeconds));

        var attemptTimeout = TimeSpan.FromSeconds(ingestionConfig.SourceRequestTimeoutSeconds);

        services.AddHttpClient(PlonkItSourceExtractor.HttpClientName, client =>
            {
                // Identify ourselves: an unattended reader that says who it is and how to reach the
                // author is one a site operator can contact rather than simply block.
                client.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
                client.Timeout = overallTimeout;
            })
            // Outside the pipeline, so a guide host that trips the circuit breaker fails one source
            // rather than escaping the extractor and ending the whole run.
            .AddHttpMessageHandler(() => new ResilienceRejectionHandler())
            .AddResilienceHandler(
                "ContentSourceResiliencePipeline",
                builder => ResiliencePipelines.AddContentSourceResiliencePipeline(builder, attemptTimeout));

        // Registered against both ports: the same adapter knows how to list the site's pages and how
        // to read one of them.
        services.AddSingleton<PlonkItSourceExtractor>();
        services.AddSingleton<ISourceExtractor>(sp => sp.GetRequiredService<PlonkItSourceExtractor>());
        services.AddSingleton<ISourceCatalog>(sp => sp.GetRequiredService<PlonkItSourceExtractor>());

        // The second guide site that indexes itself: fewer countries, far more detail per country.
        services.AddSingleton<RmrgSourceExtractor>();
        services.AddSingleton<ISourceExtractor>(sp => sp.GetRequiredService<RmrgSourceExtractor>());
        services.AddSingleton<ISourceCatalog>(sp => sp.GetRequiredService<RmrgSourceExtractor>());

        // One extractor per source family. The registry picks between them, so a new family is a
        // class plus a line here.
        services.AddSingleton<ISourceExtractor, ImgurAlbumSourceExtractor>();
        services.AddSingleton<ISourceExtractor, GoogleDocSourceExtractor>();
        services.AddSingleton<ISourceExtractor, GoogleSlidesSourceExtractor>();
        services.AddSingleton<ISourceExtractor, GoogleSheetSourceExtractor>();
        services.AddSingleton<ISourceExtractor, DirectImageSourceExtractor>();

        // A community library published as a spreadsheet; opt-in, and inert until a sheet id is set.
        services.AddSingleton<ISourceCatalog, MetaLibrarySourceCatalog>();

        services.AddSingleton<ISourceExtractorRegistry, SourceExtractorRegistry>();

        // Fetches images from hosts that refuse the AI provider, on the same polite pipeline as the
        // rest of the ingestion traffic.
        services.AddHttpClient(FileSystemImageRelay.HttpClientName, client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
                client.Timeout = overallTimeout;
            })
            // The relay chases redirects itself so it can rewrite the referer at each hop; letting the
            // handler follow them silently is what makes a regional image mirror answer 403.
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler(() => new ResilienceRejectionHandler())
            .AddResilienceHandler(
                "ContentSourceResiliencePipeline",
                builder => ResiliencePipelines.AddContentSourceResiliencePipeline(builder, attemptTimeout));

        services.AddSingleton<IImageRelay, FileSystemImageRelay>();
    }

    /// <summary>
    /// The vector store holding indexed guide content. Registered unconditionally for the same reason
    /// as the chat services. Nothing connects to Qdrant until a query or an ingest actually runs.
    /// </summary>
    private static void AddKnowledgeIndex(
        this IServiceCollection services,
        IConfiguration configuration,
        AiConfiguration aiConfig)
    {
        // Defaulted rather than null-forgiving: with AI off the connection string is legitimately
        // absent, and resolving the client must not throw just because the graph was built.
        var qdrantConnectionString =
            configuration.GetConnectionString(ConfigKeys.QDrantConnectionString) ?? "localhost";

        // The collection follows the embedding model in use, which EmbeddingModelSelector may change.
        services.AddSingleton<IKnowledgeIndex>(provider => new QdrantKnowledgeIndex(
            new QdrantClient(qdrantConnectionString),
            provider.GetRequiredService<EmbeddingModelSelector>()));

        // The index's country names, which every question is matched against: read once and kept. And
        // the query planner's pause after a timeout, which must outlive the question that timed out.
        services.AddSingleton<KnowledgeCountryDirectory>();
        services.AddSingleton<QueryPlannerPause>();

        // What PlonkIt has too, for questions asking for a clue that is not common knowledge, and the
        // clues drawn at random for those that name nothing to look for.
        services.AddSingleton<MainGuideOverlap>();
        services.AddSingleton<ClueSampler>();

        // Whether today's indexing run was cut short by the embedding provider, which the retry job reads,
        // and the gate that keeps the two jobs from indexing at once.
        services.AddSingleton<IngestionRetryTracker>();

        // The clue of the day's look at each candidate (#555): scoped, as it claims from the allowance.
        services.AddScoped<ClueOfTheDayCheck>();
    }
}
