using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.ClubMemberActivity;

public sealed class ActivityStatisticsHandlers(
    IClubRepository clubs,
    IClubMemberRepository clubMembers,
    IHistoryRepository history,
    IOptions<GeoGuessrConfiguration> geoGuessrConfig)
    : IRequestHandler<ClubStatisticsQuery, Result<ClubStatistics>>,
      IRequestHandler<PlayerStatisticsQuery, Result<PlayerStatistics>>
{
    private readonly Guid _mainClubId = geoGuessrConfig.Value.MainClub.ClubId;

    public async Task<Result<ClubStatistics>> Handle(ClubStatisticsQuery request, CancellationToken cancellationToken)
    {
        var club = await clubs.ReadClubByIdAsync(request.ClubId ?? _mainClubId, cancellationToken).ConfigureAwait(false);
        if (club is null)
        {
            return ClubStatisticsErrors.UnknownClub;
        }

        // Current members only, each with the snapshots of their current membership (#554).
        var entries = await history
            .ReadHistoryEntryProjectionsByClubIdAsync(club.ClubId, cancellationToken)
            .ConfigureAwait(false);

        // Per member, average the XP *gained* between consecutive snapshots, in chronological order.
        // The interval in which they joined has no snapshot before it, so it never counts, and a
        // member with a single snapshot has no gains yet and is left out.
        var averagePointsEarned = entries
            .GroupBy(e => e.UserId)
            .Select(g => MembershipHistory
                .SinceJoined(g, e => e.Timestamp, g.First().MemberJoinedAt)
                .OrderBy(e => e.Timestamp)
                .Select(e => e.Xp)
                .ToList())
            .Where(xpSnapshots => xpSnapshots.Count >= 2)
            .Select(xpSnapshots => xpSnapshots
                .Skip(1)
                .Zip(xpSnapshots, (a, b) => a - b)
                .Average())
            .Order()
            .ToList();

        if (averagePointsEarned.Count == 0)
        {
            return ClubStatisticsErrors.NoHistory(club.Name);
        }

        var averagePoints = averagePointsEarned.Average();
        var minPoints = averagePointsEarned.Min();
        var firstQuartilePoints = averagePointsEarned.Skip(averagePointsEarned.Count / 4).First();
        var medianPoints = averagePointsEarned.Skip(averagePointsEarned.Count / 2).First();
        var thirdQuartilePoints = averagePointsEarned.Skip(averagePointsEarned.Count * 3 / 4).First();
        var maxPoints = averagePointsEarned.Max();

        return new ClubStatistics(club.Name, averagePointsEarned.Count, averagePoints, minPoints, firstQuartilePoints, medianPoints,
            thirdQuartilePoints, maxPoints);
    }

    public async Task<Result<PlayerStatistics>> Handle(PlayerStatisticsQuery request, CancellationToken cancellationToken)
    {
        var clubMember = await clubMembers
            .ReadClubMemberByUserIdAsync(request.UserId, cancellationToken)
            .ConfigureAwait(false);

        if (clubMember is null)
        {
            return PlayerStatisticsErrors.UnknownPlayer;
        }

        var nickname = clubMember.User.Nickname;
        if (clubMember.ClubId is not { } clubId)
        {
            return PlayerStatisticsErrors.NotInAClub(nickname);
        }

        var allEntries = await history
            .ReadHistoryEntriesByUserIdAsync(request.UserId, clubId, cancellationToken)
            .ConfigureAwait(false);

        // Only the current membership counts (#554).
        var entries = MembershipHistory.SinceJoined(allEntries, e => e.Timestamp, clubMember.JoinedAt);

        if (entries.Count == 0)
        {
            return new PlayerStatistics(nickname, DateTimeOffset.UtcNow, 0, 0, 0, 0, 0, 0, 0);
        }

        var earliestTime = entries.Select(e => e.Timestamp).Min();

        var points = entries
            .OrderBy(e => e.Timestamp)
            .Select(e => e.Xp)
            .ToList();

        // Gains between snapshots in chronological order, then sorted by size for the quartiles (#636).
        var pointDifferences = points
            .Skip(1)
            .Zip(points, (a, b) => a - b)
            .Order()
            .ToList();

        // A single snapshot has no gains yet, and every new member has one after their first check.
        if (pointDifferences.Count == 0)
        {
            return new PlayerStatistics(nickname, earliestTime, 0, 0, 0, 0, 0, 0, 0);
        }

        var numEntries = pointDifferences.Count;
        var averagePoints = pointDifferences.Average();
        var minPoints = pointDifferences.Min();
        var firstQuartilePoints = pointDifferences.Skip(pointDifferences.Count / 4).First();
        var medianPoints = pointDifferences.Skip(pointDifferences.Count / 2).First();
        var thirdQuartilePoints = pointDifferences.Skip(pointDifferences.Count * 3 / 4).First();
        var maxPoints = pointDifferences.Max();

        return new PlayerStatistics(nickname, earliestTime, numEntries, averagePoints, minPoints,
            firstQuartilePoints, medianPoints, thirdQuartilePoints, maxPoints);
    }
}
