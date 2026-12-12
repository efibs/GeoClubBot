namespace Entities;

/// <summary>
/// What a quiz picture is about (#581), tagged by the rating model from a fixed list so the tags stay
/// consistent and a member can ask for one. Stored by name: never renumber, and add new ones at the end.
/// </summary>
public enum AiQuizTopic
{
    Bollards,
    UtilityPoles,
    RoadSigns,
    LicencePlates,
    RoadLines,
    Vegetation,
    Architecture,
    Landscape,
    Vehicles,
    GoogleCar,
    WritingAndLanguage,
    Other
}

public static class AiQuizTopics
{
    /// <summary>Every topic, in the order shown.</summary>
    public static readonly IReadOnlyList<AiQuizTopic> All = Enum.GetValues<AiQuizTopic>();

    /// <summary>The topic as members read it.</summary>
    public static string NameOf(AiQuizTopic topic) => topic switch
    {
        AiQuizTopic.Bollards => "Bollards",
        AiQuizTopic.UtilityPoles => "Utility poles",
        AiQuizTopic.RoadSigns => "Road signs",
        AiQuizTopic.LicencePlates => "Licence plates",
        AiQuizTopic.RoadLines => "Road lines",
        AiQuizTopic.Vegetation => "Vegetation",
        AiQuizTopic.Architecture => "Architecture",
        AiQuizTopic.Landscape => "Landscape",
        AiQuizTopic.Vehicles => "Cars & vehicles",
        AiQuizTopic.GoogleCar => "Google car & camera",
        AiQuizTopic.WritingAndLanguage => "Writing & language",
        _ => "Other"
    };

    // Stryker disable once all : lookup data
    private static readonly (string Word, AiQuizTopic Topic)[] Synonyms =
    [
        ("bollard", AiQuizTopic.Bollards),
        ("utility pole", AiQuizTopic.UtilityPoles),
        ("pole", AiQuizTopic.UtilityPoles),
        ("road sign", AiQuizTopic.RoadSigns),
        ("sign", AiQuizTopic.RoadSigns),
        ("licence plate", AiQuizTopic.LicencePlates),
        ("license plate", AiQuizTopic.LicencePlates),
        ("number plate", AiQuizTopic.LicencePlates),
        ("plate", AiQuizTopic.LicencePlates),
        ("road line", AiQuizTopic.RoadLines),
        ("road marking", AiQuizTopic.RoadLines),
        ("line", AiQuizTopic.RoadLines),
        ("vegetation", AiQuizTopic.Vegetation),
        ("tree", AiQuizTopic.Vegetation),
        ("plant", AiQuizTopic.Vegetation),
        ("architecture", AiQuizTopic.Architecture),
        ("building", AiQuizTopic.Architecture),
        ("house", AiQuizTopic.Architecture),
        ("landscape", AiQuizTopic.Landscape),
        ("terrain", AiQuizTopic.Landscape),
        ("scenery", AiQuizTopic.Landscape),
        ("google car", AiQuizTopic.GoogleCar),
        ("camera", AiQuizTopic.GoogleCar),
        ("car meta", AiQuizTopic.GoogleCar),
        ("vehicle", AiQuizTopic.Vehicles),
        ("car", AiQuizTopic.Vehicles),
        ("writing", AiQuizTopic.WritingAndLanguage),
        ("language", AiQuizTopic.WritingAndLanguage),
        ("script", AiQuizTopic.WritingAndLanguage),
        ("alphabet", AiQuizTopic.WritingAndLanguage),
        ("other", AiQuizTopic.Other)
    ];

    /// <summary>
    /// A topic as the rating model or a member wrote it: a name from the list, the enum's own name, or a
    /// common word for it ("poles", "license plates", "trees"). Null when it is none of them.
    /// </summary>
    public static AiQuizTopic? Parse(string? value)
    {
        var flat = string.Join(' ', (value ?? string.Empty).ToLowerInvariant()
            .Split([' ', '\t', '-', '_', '.', ',', ';', '"', '\'', '*', '(', ')'], StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length == 0)
        {
            return null;
        }

        foreach (var topic in All)
        {
            if (string.Equals(flat, NameOf(topic), StringComparison.OrdinalIgnoreCase)
                || string.Equals(flat.Replace(" ", string.Empty, StringComparison.Ordinal), topic.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return topic;
            }
        }

        // The first word for a topic that the answer starts with: "Utility poles and wires" is poles.
        foreach (var (word, topic) in Synonyms)
        {
            if (flat.StartsWith(word, StringComparison.Ordinal))
            {
                return topic;
            }
        }

        return null;
    }
}
