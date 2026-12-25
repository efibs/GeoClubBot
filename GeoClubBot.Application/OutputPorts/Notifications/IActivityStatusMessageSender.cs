using Entities;

namespace UseCases.OutputPorts.Notifications;

public interface IActivityStatusMessageSender
{
    /// <param name="requirements">The club's requirements for the header, e.g. "streak 6 · club missions 2".</param>
    /// <param name="maxNumStrikes">How many strikes a member of the club may have before they are out.</param>
    Task SendActivityStatusUpdateMessageAsync(List<ClubMemberActivityStatus> statuses, string clubName, string requirements, int maxNumStrikes, CancellationToken cancellationToken = default);

    Task SendAverageXpMessageAsync(
        List<ClubMemberAverageXp> topMembers,
        List<ClubMemberAverageXp> bottomMembers,
        string clubName,
        int historyDepth,
        CancellationToken cancellationToken = default);

    Task SendMissionCompletionMessageAsync(
        List<ClubMemberMissionCompletion> slowestMembers,
        List<ClubMemberMissionCompletion> unfinishedMembers,
        TimeSpan averageWindow,
        CancellationToken cancellationToken = default);
}
