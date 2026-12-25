using Entities;

namespace UseCases.OutputPorts.Notifications;

/// <param name="MentionedUserIds">The only Discord users this message may notify.</param>
public sealed record ActivityReportMessage(string Text, IReadOnlyList<ulong> MentionedUserIds);

/// <summary>
/// Pure-function port that turns activity-check results into ready-to-send messages, each within
/// the platform's length limit. Implementations are platform-specific (Discord, email, Slack, ...).
/// </summary>
public interface IActivityStatusMessageFormatter
{
    /// <summary>
    /// Renders the outcome of a check: the members out of strikes, those with a new strike, and those
    /// who had an individual target. Linked members who got a strike are mentioned.
    /// </summary>
    /// <param name="requirements">The club's requirements, e.g. "streak 6 · club missions 2".</param>
    /// <param name="maxNumStrikes">How many strikes a member may have before they are out.</param>
    IReadOnlyList<ActivityReportMessage> FormatStatusUpdate(
        IReadOnlyList<ClubMemberActivityStatus> statuses, string clubName, string requirements, int maxNumStrikes);

    /// <summary>Renders the top / bottom average-XP summary. Empty when there is nobody to name.</summary>
    IReadOnlyList<ActivityReportMessage> FormatAverageXpSummary(
        IReadOnlyList<ClubMemberAverageXp> topMembers,
        IReadOnlyList<ClubMemberAverageXp> bottomMembers,
        int historyDepth);

    /// <summary>
    /// Renders the mission-completion report: the members slowest to finish their claimed board
    /// missions within <paramref name="averageWindow"/>, and those who left claims unfinished.
    /// Empty when there is nobody to name.
    /// </summary>
    IReadOnlyList<ActivityReportMessage> FormatMissionCompletionSummary(
        IReadOnlyList<ClubMemberMissionCompletion> slowestMembers,
        IReadOnlyList<ClubMemberMissionCompletion> unfinishedMembers,
        TimeSpan averageWindow);
}
