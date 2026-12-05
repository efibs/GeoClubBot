namespace UseCases.UseCases.ClubMemberActivity;

/// <summary>
/// Which of a member's weekly snapshots in a club tell how active they are there now (#554).
/// </summary>
/// <remarks>
/// Snapshots are kept per club and never deleted when a member leaves, so one who left and came back
/// (or switched away and back) still has the snapshots of their earlier membership. Comparing the
/// first snapshot of the new membership with the last of the old one makes a single "week" of the
/// whole time away, and the club XP reset on rejoining makes it zero or negative. Only snapshots
/// taken since the member last joined count. The first of them has no earlier snapshot of the same
/// membership, so the interval in which they joined, usually a partial week, never counts either.
/// </remarks>
public static class MembershipHistory
{
    /// <summary>The snapshots taken since <paramref name="joinedAt"/>; all of them when it is unknown.</summary>
    public static List<T> SinceJoined<T>(
        IEnumerable<T> snapshots,
        Func<T, DateTimeOffset> timestampOf,
        DateTimeOffset? joinedAt) =>
        joinedAt is { } joined
            ? snapshots.Where(s => timestampOf(s) >= joined).ToList()
            : snapshots.ToList();
}
