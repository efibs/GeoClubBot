namespace UseCases.OutputPorts.GeoGuessr;

/// <summary>Links to GeoGuessr's website, for members to open.</summary>
public static class GeoGuessrLinks
{
    /// <summary>Where a challenge is played.</summary>
    public static string Challenge(string challengeId) => $"https://www.geoguessr.com/challenge/{challengeId}";
}
