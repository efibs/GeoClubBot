namespace Entities;

/// <summary>How the members' average XP per weekly check (raw XP, not rule XP) spreads over a club.</summary>
/// <param name="NumMembers">The members counted: those with at least one full interval between two checks.</param>
public record ClubStatistics(
    string ClubName,
    int NumMembers,
    double AverageAveragePoints,
    double MinAveragePoints,
    double FirstQuartileAveragePoints,
    double MedianAveragePoints,
    double ThirdQuartileAveragePoints,
    double MaxAveragePoints);
