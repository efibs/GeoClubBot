using MediatR;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>Every linked pair of accounts by GeoGuessr nickname, for admins to pick one to unlink (#640).</summary>
public sealed record ReadLinkedAccountsQuery : IQuery<IReadOnlyList<LinkedAccounts>>;

/// <param name="DiscordName">Their name on the server; <c>null</c> when they are not on it.</param>
public sealed record LinkedAccounts(
    ulong DiscordUserId, string? DiscordName, string GeoGuessrUserId, string GeoGuessrNickname);

public sealed class ReadLinkedAccountsHandler(
    IGeoGuessrUserRepository users,
    IDiscordGuildMembershipAccess guildMembership)
    : IRequestHandler<ReadLinkedAccountsQuery, IReadOnlyList<LinkedAccounts>>
{
    public async Task<IReadOnlyList<LinkedAccounts>> Handle(
        ReadLinkedAccountsQuery request, CancellationToken cancellationToken)
    {
        var linked = await users.ReadAllLinkedUsersAsync(cancellationToken).ConfigureAwait(false);
        var discordNames = guildMembership.GetDisplayNames([.. linked.Select(u => u.DiscordUserId!.Value)]);

        return
        [
            .. linked
                .OrderBy(u => u.Nickname, StringComparer.OrdinalIgnoreCase)
                .ThenBy(u => u.UserId, StringComparer.Ordinal)
                .Select(u => new LinkedAccounts(
                    u.DiscordUserId!.Value,
                    discordNames.GetValueOrDefault(u.DiscordUserId.Value),
                    u.UserId,
                    u.Nickname)),
        ];
    }
}
