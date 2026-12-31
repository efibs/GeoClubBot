namespace Configuration;

/// <summary>
/// A guide shown as a tab of the Club Dashboard Activity. The guide is a web app of its own, in a
/// container only the bot can reach; the bot checks who may read it and forwards their requests.
/// </summary>
public class GuideConfiguration
{
    /// <summary>Names the guide in addresses: lower-case letters, digits and single hyphens, unique.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The tab's title.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Where the bot reaches the guide, e.g. <c>http://my-guide:8080</c>.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Members with any of these roles may read the guide. Discord administrators always may; an empty
    /// list means nobody else.
    /// </summary>
    public List<ulong> RoleIds { get; set; } = [];
}
