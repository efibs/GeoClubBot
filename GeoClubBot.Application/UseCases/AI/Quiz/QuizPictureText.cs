using System.Text.RegularExpressions;
using UseCases.UseCases.AI.Retrieval;
using UseCases.UseCases.AI.Tools;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>
/// Whether the words written on a quiz picture give its answer away (#538). The vision model copies out
/// the writing, and the bot checks it against its own lists rather than take the model's word: asked
/// whether a map of Oslo named the country, a model said no, and a lamp arm captioned "not seen in
/// Southern Lima" was asked as "Which country is this?".
///
/// A country named anywhere gives the picture away, as does a town or region of the picture's own
/// country, the country's internet domain, and a city of a million or more wherever it is (a sign to
/// Berlin on a Polish road). Towns elsewhere are left alone: their names are everyday words too often
/// ("Most", "Orange", "Normal") to hold against a picture from another country.
///
/// Pure, so every rule is pinned by a test.
/// </summary>
public static partial class QuizPictureText
{
    /// <summary>A town this large gives the picture away wherever it lies: a sign pointing to it says where the road goes.</summary>
    public const long WorldCityPopulation = 1_000_000;

    /// <summary>Shorter names are too often another word or an abbreviation on a sign: "Ede", "Bar", "Mie".</summary>
    private const int MinPlaceNameLength = 4;

    /// <summary>Words of an answer that say nothing on their own: "Far northern Honshu" is told by "Honshu".</summary>
    // Stryker disable once all : lookup data
    private static readonly HashSet<string> PlainWords =
    [
        with(StringComparer.Ordinal),
        "with", "from", "near", "along", "around", "between", "part", "parts", "side", "area", "areas", "the", "and",
        "only", "most", "mostly", "more", "less", "very", "far", "inner", "outer", "rural", "urban", "city", "cities",
        "town", "towns", "mountains", "mountain", "valley", "region", "regions", "province", "provinces", "state",
        "states", "county", "counties", "district", "districts", "prefecture", "prefectures", "territory", "island",
        "islands", "coast", "coastal", "north", "south", "east", "west", "northern", "southern", "eastern", "western",
        "central", "centre", "center", "upper", "lower", "middle", "interior", "black", "white", "yellow", "red",
        "blue", "green", "orange", "grey", "gray", "brown"
    ];

    /// <summary>
    /// The first place the writing names that gives the picture away, as the lists name it; null when it
    /// names none. <paramref name="places"/> may be empty, when only countries and domains are checked.
    /// </summary>
    /// <param name="text">The words the model copied off the picture.</param>
    /// <param name="countryCode">The ISO code of the country the picture is filed under.</param>
    /// <param name="places">The towns and regions known.</param>
    /// <param name="countries">Every country's names, adjectives and short forms.</param>
    public static string? NamedPlace(string? text, string countryCode, PlaceIndex places, CountryGazetteer countries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(countryCode);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(countries);

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (countries.FindMentions(text) is { Count: > 0 } mentioned)
        {
            return mentioned[0].Name;
        }

        if (Domain(text, countryCode) is { } domain)
        {
            return domain;
        }

        if (places.IsEmpty)
        {
            return null;
        }

        var words = RegionMention.Normalise(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var start = 0; start < words.Length; start++)
        {
            for (var length = Math.Min(PlaceIndex.MaxNameWords, words.Length - start); length > 0; length--)
            {
                var name = string.Join(' ', words, start, length);
                if (name.Length < MinPlaceNameLength || RegionMention.IsGenericName(name))
                {
                    continue;
                }

                var place = places.Find(name).FirstOrDefault(candidate =>
                    string.Equals(candidate.CountryCode, countryCode, StringComparison.OrdinalIgnoreCase)
                    || candidate.Population >= WorldCityPopulation);
                if (place is not null)
                {
                    return place.Name;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the writing spells out an answer: any telling word of a region ("Honshu" in "Far northern
    /// Honshu"), or at least half the telling words of a thing ("red reflector" for "Red reflector on the
    /// bollard"). An answer with no telling word is never found.
    /// </summary>
    /// <param name="wholeName">True for a place, found by any one of its words; false for a thing, found by half of them.</param>
    public static bool SpellsOut(string? text, string answer, bool wholeName)
    {
        ArgumentNullException.ThrowIfNull(answer);

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var written = RegionMention.Normalise(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var telling = RegionMention.Normalise(answer).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Length >= MinPlaceNameLength && !PlainWords.Contains(word))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (telling.Count == 0)
        {
            return false;
        }

        var found = telling.Count(written.Contains);
        return wholeName ? found > 0 : found * 2 >= telling.Count;
    }

    /// <summary>The country's internet domain written as part of an address ("www.vegvesen.no"); null when none is.</summary>
    private static string? Domain(string text, string countryCode)
    {
        var tld = string.Equals(countryCode, "GB", StringComparison.OrdinalIgnoreCase) ? "uk" : countryCode.ToLowerInvariant();
        foreach (Match match in Address().Matches(text.ToLowerInvariant()))
        {
            if (match.Groups["tld"].Value == tld)
            {
                return match.Value;
            }
        }

        return null;
    }

    /// <summary>"vegvesen.no", "www.example.co.uk": a name, a dot, and a two-letter ending not followed by more of the word.</summary>
    [GeneratedRegex(@"[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?<tld>[a-z]{2})(?![a-z0-9-])", RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
