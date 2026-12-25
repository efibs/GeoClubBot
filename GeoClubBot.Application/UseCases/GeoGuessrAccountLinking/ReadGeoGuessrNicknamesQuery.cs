using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.Abstractions;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>
/// The nicknames of GeoGuessr accounts, for showing admins a name instead of an id (#640): as the bot knows
/// them, else read from their profile (an account asking to be linked is often in no club). An account whose
/// nickname cannot be read is missing from the answer; the query never fails because of it.
/// </summary>
public sealed record ReadGeoGuessrNicknamesQuery(IReadOnlyCollection<string> GeoGuessrUserIds)
    : IQuery<IReadOnlyDictionary<string, string>>;

public sealed partial class ReadGeoGuessrNicknamesHandler(
    IGeoGuessrUserRepository users,
    IGeoGuessrUserProfileReader profiles,
    ILogger<ReadGeoGuessrNicknamesHandler> logger)
    : IRequestHandler<ReadGeoGuessrNicknamesQuery, IReadOnlyDictionary<string, string>>
{
    /// <summary>A name is not worth waiting longer for, e.g. through the retries of an unreachable GeoGuessr.</summary>
    private static readonly TimeSpan ProfileTimeout = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyDictionary<string, string>> Handle(
        ReadGeoGuessrNicknamesQuery request, CancellationToken cancellationToken)
    {
        var nicknames = new Dictionary<string, string>();
        var unknown = new List<string>();

        foreach (var userId in request.GeoGuessrUserIds.Distinct())
        {
            var user = await users.ReadUserByUserIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                unknown.Add(userId);
            }
            else
            {
                nicknames[userId] = user.Nickname;
            }
        }

        var read = await Task
            .WhenAll(unknown.Select(userId => ReadFromProfileAsync(userId, cancellationToken)))
            .ConfigureAwait(false);

        foreach (var (userId, nickname) in unknown.Zip(read))
        {
            if (!string.IsNullOrWhiteSpace(nickname))
            {
                nicknames[userId] = nickname;
            }
        }

        return nicknames;
    }

    private async Task<string?> ReadFromProfileAsync(string userId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProfileTimeout);

        try
        {
            var profile = await profiles.ReadUserProfileAsync(userId, timeout.Token).ConfigureAwait(false);
            return profile?.Nick;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogNicknameUnreadable(ex, userId);
            return null;
        }
    }

    [LoggerMessage(LogLevel.Warning,
        "Could not read the nickname of GeoGuessr user {GeoGuessrUserId}; their user id is shown instead.")]
    partial void LogNicknameUnreadable(Exception ex, string geoGuessrUserId);
}
