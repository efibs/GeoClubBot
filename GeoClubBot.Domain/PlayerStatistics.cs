namespace Entities;

/// <summary>A member's XP per weekly check (raw XP, not rule XP) in their current club.</summary>
/// <param name="NumHistoryEntries">The intervals between two checks the figures are taken from; 0 when there is none yet.</param>
public record PlayerStatistics(
    string Nickname,
    DateTimeOffset HistorySince,
    int NumHistoryEntries,
    double AveragePoints,
    int MinPoints,
    int FirstQuartilePoints,
    int MedianPoints,
    int ThirdQuartilePoints,
    int MaxPoints);
