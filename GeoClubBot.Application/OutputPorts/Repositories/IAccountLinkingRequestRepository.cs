using Entities;

namespace UseCases.OutputPorts.Repositories;

public interface IAccountLinkingRequestRepository
{
    void AddRequest(GeoGuessrAccountLinkingRequest request);

    Task<GeoGuessrAccountLinkingRequest?> ReadRequestAsync(ulong discordUserId, string geoGuessrUserId, CancellationToken cancellationToken = default);

    /// <summary>Reads a request tracked for changes, which are saved with the unit of work.</summary>
    Task<GeoGuessrAccountLinkingRequest?> ReadForUpdateAsync(ulong discordUserId, string geoGuessrUserId, CancellationToken cancellationToken = default);

    Task<GeoGuessrAccountLinkingRequest?> ReadRequestAsync(ulong discordUserId, CancellationToken cancellationToken = default);

    Task<List<GeoGuessrAccountLinkingRequest>> ReadAllRequestsAsync(CancellationToken cancellationToken = default);

    /// <summary>The requests started before <paramref name="cutoff"/>, oldest first.</summary>
    Task<List<GeoGuessrAccountLinkingRequest>> ReadRequestsCreatedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);

    void DeleteRequest(GeoGuessrAccountLinkingRequest request);
}
