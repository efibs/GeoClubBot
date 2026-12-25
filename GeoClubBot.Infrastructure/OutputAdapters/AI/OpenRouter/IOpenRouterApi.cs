using Infrastructure.OutputAdapters.AI.OpenRouter.Dtos;
using Infrastructure.OutputAdapters.Http;
using Refit;

namespace Infrastructure.OutputAdapters.AI.OpenRouter;

/// <summary>
/// Declarative binding to the OpenRouter REST API, mirroring how <c>IGeoGuessrApi</c> wraps the
/// GeoGuessr API. Authentication, base address and resilience are configured on the named HttpClient.
/// </summary>
public interface IOpenRouterApi
{
    [Get("/api/v1/models")]
    Task<OpenRouterModelsResponseDto> ReadModelsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The provider endpoints serving one model. <paramref name="slug"/> keeps its variant suffix
    /// (<c>inkling:free</c>): the free variant's endpoints are the ones the bot is routed to, and the
    /// escaped colon is accepted.
    /// </summary>
    [Get("/api/v1/models/{author}/{slug}/endpoints")]
    Task<OpenRouterModelEndpointsResponseDto> ReadModelEndpointsAsync(
        string author,
        string slug,
        CancellationToken cancellationToken = default);

    /// <param name="timeout">
    /// Longest this one request may take, read by <see cref="ResponseBodyDeadlineHandler"/>; not sent. Null
    /// keeps the handler's own limit.
    /// </param>
    [Post("/api/v1/chat/completions")]
    Task<OpenRouterChatResponseDto> CreateChatCompletionAsync(
        [Body] OpenRouterChatRequestDto request,
        [Property(ResponseBodyDeadlineHandler.TimeoutProperty)] TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The embedding models OpenRouter serves. Separate from <see cref="ReadModelsAsync"/>, which lists
    /// chat models only, and public like it.
    /// </summary>
    [Get("/api/v1/embeddings/models")]
    Task<OpenRouterModelsResponseDto> ReadEmbeddingModelsAsync(CancellationToken cancellationToken = default);

    [Post("/api/v1/embeddings")]
    Task<OpenRouterEmbeddingResponseDto> CreateEmbeddingsAsync(
        [Body] OpenRouterEmbeddingRequestDto request,
        CancellationToken cancellationToken = default);
}
