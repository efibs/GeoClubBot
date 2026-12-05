using System.Text;
using System.Text.RegularExpressions;
using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.Conversations;

namespace UseCases.UseCases.AI.ClueOfTheDay;

/// <summary>What the vision model made of one candidate clue.</summary>
/// <param name="Understood">Whether the reply was the form asked for at all; one that was not says nothing of the clue.</param>
/// <param name="Usable">Whether the clue may be posted: the picture shows it and an explanation could be written.</param>
/// <param name="Explanation">For a usable clue, the post's own words: what to look for and where.</param>
/// <param name="Reason">For a clue turned down, why, in the model's words (for the log).</param>
public sealed record ClueCheckVerdict(bool Understood, bool Usable, string? Explanation, string? Reason)
{
    public static readonly ClueCheckVerdict NotUnderstood = new(false, false, null, null);
}

/// <summary>
/// What a vision model is asked about a candidate clue of the day (#555), and what is made of its reply.
/// Pure, so the prompt and every check on the reply are pinned by tests.
///
/// The clue of the day was drawn by its words alone, and posted with whatever picture came with them:
/// a bar-chart icon, an orange triangle, an arrow, a difficulty badge, a heat map of where a roof
/// ornament is found with no roof in sight. Its words were copied as they stood in the guide, so
/// "double the size of a normal one" never said what the normal one is, and a village was described
/// without its name, which only the heading held. The model sees what the members will see, the
/// picture, with the guide's words and headings, turns down a picture that is no clue, and writes a few
/// sentences that stand on their own for one that is.
/// </summary>
public static partial class ClueOfTheDayCheckPrompt
{
    /// <summary>Low, so the verdict does not hang on the draw of the sampler.</summary>
    public const double Temperature = 0.2;

    /// <summary>Longest explanation posted; a longer one is cut at a sentence.</summary>
    public const int MaxExplanationLength = 500;

    public const string SystemPrompt = """
        You choose the "clue of the day" for a GeoGuessr club: one picture from a community guide, posted
        to the members with a few sentences on what it teaches. A good clue is something a player can spot
        in Street View that tells them where they are.

        You are shown the picture and what the guide says around it. Judge two things:

        1. Picture: does the picture itself show the clue as a player would see it in the game (a pole, a
           sign, a bollard, a road marking, a car, a building, a roof, a plant, the landscape, a Street View
           screenshot)? Answer "no" for an icon, symbol, arrow, shape, badge, number, logo, flag, chart or
           diagram, for a map or heat map on its own (it shows where, not what), for a guide's title card,
           and for a picture of text.
        2. Words: can a clue that stands on its own be told from the guide's words, its headings and the
           picture? Answer "no" when the words describe no clue a player could use, or rest on something
           neither shown nor described ("the normal one", "as above", "this one") so that nobody could tell
           what is meant.

        When both are "yes", write the explanation: one to three short sentences saying what to look for in
        the picture and where it is found (the country, and the region, town or road when the guide names
        one, a heading included). Use only what the guide says and what the picture shows; never add facts
        of your own. Write plainly, without "this picture" or "the guide says", with no Markdown, no
        citations and no emoji.
        """;

    /// <summary>The messages for one candidate: the task, then what the guide says of it and the picture itself.</summary>
    /// <param name="countryName">The country the guide files the picture under, as a reader would name it; null when it is none known.</param>
    /// <param name="image">The picture as the model receives it: inline when the relay holds a copy, by URL otherwise.</param>
    public static IReadOnlyList<AiChatMessage> BuildMessages(KnowledgeHit hit, string? countryName, string image)
    {
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentException.ThrowIfNullOrWhiteSpace(image);

        var title = hit.Title?.Trim() ?? string.Empty;
        var section = SectionLabel.Clean(hit.SectionPath);
        if (title.Length > 0 && section.StartsWith(title, StringComparison.OrdinalIgnoreCase))
        {
            section = section[title.Length..].TrimStart(' ', '>', '—').Trim();
        }

        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(countryName))
        {
            text.Append("Country: ").AppendLine(countryName.Trim());
        }

        if (title.Length > 0)
        {
            text.Append("Guide: ").AppendLine(title);
        }

        if (section.Length > 0)
        {
            text.Append("Headings: ").AppendLine(section);
        }

        text.Append("The guide says: ").AppendLine(Flatten(hit.Text, 1200));
        if (hit.HasGeneratedCaption)
        {
            text.Append("(A model described the picture as: ").Append(Flatten(hit.GeneratedCaption!, 400)).AppendLine(")");
        }

        text.AppendLine();
        text.AppendLine("Answer in exactly this form, one line each, nothing else:");
        text.AppendLine("Picture: yes or no");
        text.AppendLine("Words: yes or no");
        text.AppendLine("Reason: a few words on why not, or \"none\"");
        text.Append("Explanation: the sentences for the post, or \"none\"");

        return
        [
            AiChatMessage.System(SystemPrompt),
            AiChatMessage.User(text.ToString(), [image])
        ];
    }

    /// <summary>
    /// Reads a reply into a verdict. A clue is usable only when both answers are "yes" and an explanation
    /// that reads as text was written; a refusal, token soup or another form is not understood.
    /// </summary>
    public static ClueCheckVerdict Parse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply)
            || GuardrailVerdictDetector.IsVerdict(reply)
            || GarbledTextDetector.IsGarbled(reply))
        {
            return ClueCheckVerdict.NotUnderstood;
        }

        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? last = null;
        foreach (var raw in reply.Split('\n'))
        {
            var line = Markup().Replace(raw, string.Empty).Trim();
            if (Field().Match(line) is { Success: true } field && IsKnown(field.Groups["key"].Value))
            {
                last = field.Groups["key"].Value.Trim();
                fields.TryAdd(last, field.Groups["value"].Value.Trim());
            }
            else if (line.Length > 0 && string.Equals(last, "Explanation", StringComparison.OrdinalIgnoreCase))
            {
                // An explanation the model broke over lines.
                fields["Explanation"] = $"{fields["Explanation"]} {line}".Trim();
            }
        }

        if (!fields.TryGetValue("Picture", out var picture) || !fields.TryGetValue("Words", out var words))
        {
            return ClueCheckVerdict.NotUnderstood;
        }

        var reason = Meaningful(fields.GetValueOrDefault("Reason"));
        var explanation = Meaningful(fields.GetValueOrDefault("Explanation"));
        if (!IsYes(picture) || !IsYes(words))
        {
            return new ClueCheckVerdict(true, false, null,
                reason ?? (!IsYes(picture) ? "the picture shows no clue" : "the words tell no clue on their own"));
        }

        if (explanation is null)
        {
            return new ClueCheckVerdict(true, false, null, reason ?? "no explanation was written");
        }

        return new ClueCheckVerdict(true, true, Shorten(Citations().Replace(explanation, string.Empty).Trim()), null);
    }

    private static bool IsKnown(string key) =>
        key.Trim() is var name
        && (name.Equals("Picture", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Words", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Reason", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Explanation", StringComparison.OrdinalIgnoreCase));

    private static bool IsYes(string value) => value.TrimStart().StartsWith("yes", StringComparison.OrdinalIgnoreCase);

    /// <summary>The value, or null when it is empty or says there is none.</summary>
    private static string? Meaningful(string? value)
    {
        var flat = Spaces().Replace(value ?? string.Empty, " ").Trim().Trim('"', '“', '”').Trim();
        return flat.Length == 0
               || flat.Equals("none", StringComparison.OrdinalIgnoreCase)
               || flat.Equals("none.", StringComparison.OrdinalIgnoreCase)
               || flat.Equals("n/a", StringComparison.OrdinalIgnoreCase)
            ? null
            : flat;
    }

    /// <summary>The explanation whole up to the limit, cut at a sentence past it.</summary>
    private static string Shorten(string text)
    {
        if (text.Length <= MaxExplanationLength)
        {
            return text;
        }

        var cut = text.LastIndexOfAny(['.', '!', '?'], MaxExplanationLength - 1);
        if (cut >= MaxExplanationLength / 2)
        {
            return text[..(cut + 1)];
        }

        var word = text.LastIndexOf(' ', MaxExplanationLength - 1);
        return $"{text[..(word > MaxExplanationLength / 2 ? word : MaxExplanationLength - 1)].TrimEnd()}…";
    }

    private static string Flatten(string text, int maxLength)
    {
        var flat = Spaces().Replace(text, " ").Trim();
        return flat.Length <= maxLength ? flat : $"{flat[..maxLength].TrimEnd()}…";
    }

    /// <summary>"Picture: yes", "- **Explanation:** In Chubut…" — a label and its value.</summary>
    [GeneratedRegex(@"^[\-\*•\d\.\)\s]*(?<key>[A-Za-z]{4,12})\s*:\s*(?<value>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    [GeneratedRegex(@"\*\*|__|`", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>"[1]", "[2, 3]" a model wrote out of habit; the post cites the guide itself.</summary>
    [GeneratedRegex(@"\s*\[\d+(?:\s*[,\-–]\s*\d+)*\]", RegexOptions.CultureInvariant)]
    private static partial Regex Citations();
}
