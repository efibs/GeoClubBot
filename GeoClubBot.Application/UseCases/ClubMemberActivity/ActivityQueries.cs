using Entities;
using UseCases.Abstractions;
using Utilities;

namespace UseCases.UseCases.ClubMemberActivity;

public sealed record GetLastCheckTimeQuery : IQuery<DateTimeOffset?>;

/// <summary>
/// The member's activity in the current check period — since their club's last weekly check,
/// which runs just after GeoGuessr's board reset — with progress towards the club's requirements.
/// </summary>
public sealed record GetActivityThisWeekQuery(string UserId) : IQuery<ClubMemberActivitySummary>;

public sealed record GetActivityLastDaysQuery(string UserId, int DaysBack) : IQuery<ClubMemberActivitySummary>;

/// <param name="ClubId">The club; the main club when null.</param>
public sealed record ClubStatisticsQuery(Guid? ClubId = null) : IQuery<Result<ClubStatistics>>;

/// <summary>Why <see cref="ClubStatisticsQuery"/> has no statistics, each with a message for the member.</summary>
public static class ClubStatisticsErrors
{
    public static readonly Error UnknownClub =
        Error.NotFound("club_statistics.unknown_club", "That club is not known to the bot yet. Please pick one of the suggested clubs.");

    public static Error NoHistory(string clubName) =>
        Error.NotFound("club_statistics.no_history",
            $"There are no statistics for {clubName} yet. They start once a member has been in the club for two weekly checks.");
}

public sealed record PlayerStatisticsQuery(string UserId) : IQuery<Result<PlayerStatistics>>;

/// <summary>Why <see cref="PlayerStatisticsQuery"/> has no statistics, each with a message for the member.</summary>
public static class PlayerStatisticsErrors
{
    public static readonly Error UnknownPlayer =
        Error.NotFound("player_statistics.unknown_player", "That member is not known to the bot. Please pick one of the suggested members.");

    /// <summary>The statistics are taken from the history in the member's current club; one who left has none (#162).</summary>
    public static Error NotInAClub(string nickname) =>
        Error.NotFound("player_statistics.not_in_a_club",
            $"'{nickname}' is not in a club at the moment: statistics are only shown for a member's current club.");
}

/// <param name="ClubId">The club; the main club when null.</param>
public sealed record GetActivityLeaderboardQuery(Guid? ClubId, int HistoryDepth)
    : IQuery<GetActivityLeaderboardResult>;

public sealed record GetActivityLeaderboardResult(List<ClubMemberAverageXp>? Leaderboard, string? ClubName);
