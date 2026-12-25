using MediatR;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// Lists every open account-linking request with the names of its two accounts, for the admin dashboard.
/// </summary>
public sealed record ReadOpenAccountLinkingRequestsQuery : IQuery<IReadOnlyList<OpenAccountLinkingRequest>>;

/// <summary>An open request as admins see it; its one-time password is only for the requesting member.</summary>
/// <param name="DiscordName">Their name on the server; <c>null</c> when they are not on it.</param>
/// <param name="GeoGuessrNickname"><c>null</c> when it could not be read.</param>
public sealed record OpenAccountLinkingRequest(
    ulong DiscordUserId, string? DiscordName, string GeoGuessrUserId, string? GeoGuessrNickname);

public sealed class ReadOpenAccountLinkingRequestsQueryHandler(
    IAccountLinkingRequestRepository requests,
    IDiscordGuildMembershipAccess guildMembership,
    ISender mediator)
    : IRequestHandler<ReadOpenAccountLinkingRequestsQuery, IReadOnlyList<OpenAccountLinkingRequest>>
{
    public async Task<IReadOnlyList<OpenAccountLinkingRequest>> Handle(
        ReadOpenAccountLinkingRequestsQuery request,
        CancellationToken cancellationToken)
    {
        var open = await requests.ReadAllRequestsAsync(cancellationToken).ConfigureAwait(false);
        var discordNames = guildMembership.GetDisplayNames([.. open.Select(r => r.DiscordUserId)]);
        var nicknames = await mediator
            .Send(new ReadGeoGuessrNicknamesQuery([.. open.Select(r => r.GeoGuessrUserId)]), cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. open.Select(r => new OpenAccountLinkingRequest(
                r.DiscordUserId,
                discordNames.GetValueOrDefault(r.DiscordUserId),
                r.GeoGuessrUserId,
                nicknames.GetValueOrDefault(r.GeoGuessrUserId))),
        ];
    }
}
