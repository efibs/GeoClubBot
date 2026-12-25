namespace Entities;

/// <param name="ChallengeId">The challenge to play, set only while it is still the active one.</param>
public record ClubChallengeResult(
    string Difficulty,
    int RolePriority,
    List<ClubChallengeResultPlayer> Players,
    string? ChallengeId = null);

public record ClubChallengeResultPlayer(string UserId, string Nickname, string TotalScore, string TotalDistance);
