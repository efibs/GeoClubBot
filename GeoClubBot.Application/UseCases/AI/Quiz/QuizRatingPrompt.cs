using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Entities;
using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Tools;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>A question the model wrote for a picture, checked: the right answer, three distinct wrong ones, a difficulty.</summary>
public sealed record RatedQuizQuestion(AiQuizQuestionKind Kind, string Answer, IReadOnlyList<string> Decoys, AiQuizDifficulty Difficulty)
{
    /// <summary>One line on how to tell the right answer from the picture (#583); null when the model wrote none fit to show.</summary>
    public string? HowToTell { get; init; }

    /// <summary>
    /// Per wrong answer, in the order of <see cref="Decoys"/>, what would have pointed to it instead (#584);
    /// empty where the model could not back one. Empty when it wrote none at all.
    /// </summary>
    public IReadOnlyList<string> DecoyNotes { get; init; } = [];
}

/// <summary>What the guide's words teach about a picture (#538), which decides what may be asked of it.</summary>
public enum QuizLesson
{
    /// <summary>How to tell the country: "Which country is this?" and "What here is typical of it?".</summary>
    Country,

    /// <summary>Which part of the country it is from: "Where in Japan is this?" and "What here is typical of Japan?".</summary>
    Region,

    /// <summary>Nothing that tells where: no question at all.</summary>
    Neither
}

/// <param name="Questions">The questions the picture fairly makes; empty when it makes none.</param>
/// <param name="Understood">Whether the reply was the form asked for at all; a reply that was not is no rating and is asked again later.</param>
public sealed record QuizRating(IReadOnlyList<RatedQuizQuestion> Questions, bool Understood)
{
    public static readonly QuizRating NotUnderstood = new([], false);

    /// <summary>The model saw a map, which is never asked.</summary>
    public bool IsMap { get; init; }

    /// <summary>The model saw a small map set into the photo (#625), which marks where it was taken.</summary>
    public bool HasInsetMap { get; init; }

    /// <summary>The words the model copied off the picture; null when it saw none.</summary>
    public string? PictureText { get; init; }

    /// <summary>What the model says the guide's words teach; null when it did not say.</summary>
    public QuizLesson? Lesson { get; init; }

    /// <summary>What the picture is about (#581); <see cref="AiQuizTopic.Other"/> when the model named nothing on the list.</summary>
    public AiQuizTopic Topic { get; init; } = AiQuizTopic.Other;

    /// <summary>Why questions the model judged fair were not kept ("a map", "its writing names Oslo"); empty when none was withheld.</summary>
    public IReadOnlyList<string> Withheld { get; init; } = [];

    /// <summary>
    /// The picture has writing, and the towns and regions it might name could not be read to check it. No
    /// rating: the picture is left for a later run rather than asked unchecked or lost for good.
    /// </summary>
    public bool PlacesUnchecked { get; init; }
}

/// <summary>
/// What a vision model is asked about a quiz picture (#491), and what is made of its reply. Pure, so the
/// prompt and every check on the reply are pinned by tests.
///
/// The quiz once asked of any captioned picture "where is this?". It showed a guide's header card (the
/// flag, the outline, ".lv"), a map with the town names on it, and a car with nothing else in sight. The
/// model is shown what the player will see — the picture alone — and what the guide says of it, and
/// asked which questions are fair. It also writes the wrong answers, since only it knows which countries
/// or regions the picture could be mistaken for.
///
/// Its own judgement was not enough (#538): a map of Oslo and a lamp arm captioned "not seen in Southern
/// Lima" were asked as "Which country is this?", and a guy-wire the guide places in northern Honshu was
/// asked as "Which country?" when its lesson is where in Japan. So the model now says whether the picture
/// is a map, copies out its writing, and says what the guide's words teach; the bot checks the writing
/// itself (<see cref="QuizPictureText"/>) and asks only what the lesson is about.
///
/// A photo with a small map set into it slipped through all of that (#625): it is no map, and a shaded
/// region or a pin names nothing. PlonkIt marks its regional clues that way, so "Where in Rwanda?" was
/// asked with the answer coloured in. Most stick out past the photo, which the bot sees by itself
/// (<see cref="IInsetMapDetector"/>); the model then writes only the clue question. For the others, lying
/// inside the photo, the model is asked on a line of its own.
/// </summary>
public static partial class QuizRatingPrompt
{
    /// <summary>Low, so one picture is rated much the same whichever run rates it.</summary>
    public const double Temperature = 0.2;

    /// <summary>
    /// Longest answer kept. Discord cuts a button's label at 80 characters, and the option's letter goes
    /// in front.
    /// </summary>
    public const int MaxOptionLength = 70;

    /// <summary>The questions a map set into the photo answers (#625); what is typical of the country it does not tell.</summary>
    public static readonly IReadOnlyList<AiQuizQuestionKind> ToldByAnInsetMap = [AiQuizQuestionKind.Country, AiQuizQuestionKind.Region];

    /// <summary>Why they were not kept, as an admin's review shows it.</summary>
    public const string InsetMapReason = "an inset map shows the place";

    public const string SystemPrompt = """
        You write multiple-choice questions for a GeoGuessr quiz. The player sees ONE picture from a
        community guide and four answers to pick from. The player does NOT see the guide's words: you are
        given them only so you know what the picture is about, and they are shown with the answer.

        First, look at the picture alone:
        - Map: is it a map, or mostly one (a country or region outline, a coverage or distribution map,
          areas or lines drawn on a map)? A map is never asked. A photo with a small map in a corner is
          "no" here and "yes" on the next line.
        - Inset map: is a small map or outline of a country or region set into the photo or laid over its
          edge, often in a corner, with or without an area shaded or a pin on it? Look at all four corners
          and edges. It shows the player where the photo was taken, even with no name on it.
        - Text: copy out every word and number written anywhere on the picture, exactly as written:
          labels, captions, notes beside arrows, signs, place and road names, watermarks. Write "none"
          only when there is no writing at all.

        Then say what the picture is about (Topic), the one from this list that fits best: bollards,
        utility poles, road signs, licence plates, road lines, vegetation, architecture, landscape, cars &
        vehicles, Google car & camera, writing & language, other. The guide's section is a strong hint.

        Then say what the guide's words teach about the picture (Lesson):
        - country: how to tell the country, or the country and a few look-alikes.
        - region: which part of the country it is from (a region, province, state, city, "the north").
        - neither: nothing that tells where (an example of the coverage, a general remark).

        Judge three possible questions and answer each "no" unless it is fair:

        1. Country: "Which country is this?" Only when the lesson is country. Fair only when a practised
           player could narrow the picture to the country and a few look-alikes from what is visible.
           Answer "no" when the picture gives the country away (its name, flag, outline or map, internet
           domain, or a label naming it or a place in it) and when it shows too little to tell (a car
           alone, plain asphalt, generic sky or trees, a diagram that means nothing without the guide's
           words).
        2. Region: "Where in <country> is this?" Only when the lesson is region: the guide's words tie
           the picture to one part of the country. Answer "no" when the clue holds for the whole country,
           and when the picture names the region or a place in it, or marks it on an inset map.
        3. Clue: "What in this picture is typical of <country>?" Fair when the thing the guide points to
           can be seen in the picture. Answer "no" when it cannot be seen, or the picture writes it out.
           The right answer is a thing to recognise, never text printed in the picture (a road number,
           a place or shop name).

        Difficulty, for a practised player who sees the picture and the four answers: easy = most regular
        players know it; medium = known to players who study; hard = obscure, or easy to mistake for one
        of the wrong answers.

        Wrong answers must be plausible AND wrong: for a country, countries that look alike or border it;
        for a region, other parts of the same country named in the same style; for a clue, things of the
        same kind as the right answer (another tree for a tree, another pole or road marking for a pole)
        that a player might think of, but that do NOT tell this country. Never the sky, clouds, the road
        itself or anything else every picture shows, which no player would pick. A wrong
        answer must never be anything the guide's words mention, nor anything else typical of the
        country, since a player who picks it would be right. Never repeat the right answer among them.
        Keep every answer under 60 characters.

        For each question you judge fair, write its Tell: one short line (under 120 characters) a player
        can learn from, saying what in the picture points to the right answer, such as "bottle-shaped
        guy-wire guards → far northern Honshu". It must make sense on its own and answer that question:
        the country for Country, the part of the country for Region, why the thing is typical for Clue.
        Use only what the guide's words say; write "no" when they do not say how to tell.

        For each fair question, also write Why not: for each wrong answer, one short line (under 100
        characters) on what would have pointed to it instead, such as "Latvia: bollards there have a white
        reflector". Write only what you are sure of: leave out any wrong answer you cannot back, and
        write "no" when you can back none. Fewer lines are better than a guess. Never use ; inside a line.
        """;

    /// <summary>The messages for one picture: the task, then what the guide says of it and the picture itself.</summary>
    /// <param name="countryName">The country the guide files the picture under, as a reader would name it.</param>
    /// <param name="image">The picture as the model receives it: inline when the relay holds a copy, by URL otherwise.</param>
    /// <param name="insetMapFound">The bot saw a map set over the photo's edge (#625): only the clue question is asked for.</param>
    public static IReadOnlyList<AiChatMessage> BuildMessages(KnowledgeHit hit, string countryName, string image, bool insetMapFound = false)
    {
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentException.ThrowIfNullOrWhiteSpace(countryName);

        var section = SectionLabel.Clean(hit.SectionPath);
        var title = hit.Title?.Trim() ?? string.Empty;
        if (title.Length > 0 && section.StartsWith(title, StringComparison.OrdinalIgnoreCase))
        {
            section = section[title.Length..].TrimStart(' ', '>', '—').Trim();
        }

        var text = new StringBuilder();
        text.Append("Country: ").AppendLine(countryName);
        if (title.Length > 0)
        {
            text.Append("Guide: ").AppendLine(title);
        }

        if (section.Length > 0)
        {
            text.Append("Section: ").AppendLine(section);
        }

        text.Append("The guide says: ").AppendLine(Flatten(hit.Text, 800));
        if (hit.HasGeneratedCaption)
        {
            text.Append("(A model described the picture as: ").Append(Flatten(hit.GeneratedCaption!, 400)).AppendLine(")");
        }

        text.AppendLine();
        if (insetMapFound)
        {
            text.AppendLine("A small map set into this photo shows where it was taken, so only the Clue question can be asked: "
                            + "leave the Country and Region questions out, and write no Clue about the map itself.");
        }

        text.AppendLine("Answer in exactly this form, one line each, nothing else:");
        text.AppendLine("Map: yes or no");
        if (!insetMapFound)
        {
            text.AppendLine("Inset map: yes or no (is a small map or outline set into the photo or over its edge?)");
        }

        text.AppendLine("Text: every word written on the picture, separated by ; (or none)");
        if (!insetMapFound)
        {
            text.AppendLine("Country shown: yes or no (is the country's name, flag, outline or domain in the picture?)");
            text.AppendLine("Region shown: yes or no (is a region or town named in the picture?)");
        }

        text.AppendLine("Topic: one from the list");
        text.AppendLine("Lesson: country, region or neither");
        if (!insetMapFound)
        {
            text.AppendLine("Country: easy, medium, hard or no");
            text.AppendLine("Country wrong: three countries, separated by ;");
            text.AppendLine("Country tell: how to tell the country from the picture, one short line (or no)");
            text.AppendLine("Country why not: wrong answer: what would point to it, separated by ; (or no)");
            text.AppendLine("Region: easy, medium, hard or no");
            text.AppendLine("Region answer: the part of the country the picture is from");
            text.AppendLine("Region wrong: three other parts of the country, separated by ;");
            text.AppendLine("Region tell: how to tell that part of the country from the picture, one short line (or no)");
            text.AppendLine("Region why not: wrong answer: what would point to it, separated by ; (or no)");
        }

        text.AppendLine("Clue: easy, medium, hard or no");
        text.AppendLine("Clue answer: the thing in the picture that is typical, in a few words");
        text.AppendLine("Clue wrong: three other things, separated by ;");
        text.AppendLine("Clue tell: why the thing tells the country, one short line (or no)");
        text.Append("Clue why not: wrong answer: why it does not tell this country, separated by ; (or no)");

        return
        [
            AiChatMessage.System(SystemPrompt),
            AiChatMessage.User(text.ToString(), [image])
        ];
    }

    /// <summary>
    /// Reads a reply into the questions it makes, each checked: the country question's wrong answers must
    /// be three real countries other than the right one, and every answer short enough for a button. A
    /// question the model judged fair but wrote badly is left out; the picture's other questions stand.
    ///
    /// Then what the picture may be asked (#538): nothing of a map, nor of a picture whose writing names a
    /// place (<see cref="QuizPictureText"/>); only the clue of a photo with a map set into it (#625), which
    /// shows the country and marks the region; "Which country?" only when the lesson is the country, "Where
    /// in it?" only when it is a region, and nothing when the guide's words tell no place at all.
    /// </summary>
    /// <param name="countryCode">The ISO code of the country the picture is filed under, the country question's answer.</param>
    /// <param name="places">The towns and regions the picture's writing is checked against; empty when they cannot be read.</param>
    /// <param name="insetMapFound">The bot saw a map set over the photo's edge (#625), whatever the model says of one.</param>
    public static QuizRating Parse(string? reply, string countryCode, PlaceIndex places, bool insetMapFound = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(countryCode);
        ArgumentNullException.ThrowIfNull(places);

        if (string.IsNullOrWhiteSpace(reply)
            || GuardrailVerdictDetector.IsVerdict(reply)
            || GarbledTextDetector.IsGarbled(reply))
        {
            return QuizRating.NotUnderstood;
        }

        var fields = ReadFields(reply);
        var verdicts = new[] { "Country", "Region", "Clue" };
        if (!verdicts.Any(fields.ContainsKey))
        {
            return QuizRating.NotUnderstood;
        }

        var countryShown = IsYes(fields.GetValueOrDefault("Country shown"));
        var regionShown = IsYes(fields.GetValueOrDefault("Region shown"));
        var isMap = IsYes(fields.GetValueOrDefault("Map"));
        var hasInsetMap = insetMapFound || IsYes(fields.GetValueOrDefault("Inset map"));
        var text = ReadText(fields.GetValueOrDefault("Text"));
        var lesson = ReadLesson(fields.GetValueOrDefault("Lesson"));

        var questions = new List<RatedQuizQuestion>(3);

        if (!countryShown && ReadDifficulty(fields.GetValueOrDefault("Country")) is { } countryDifficulty)
        {
            var decoys = ReadCountries(fields.GetValueOrDefault("Country wrong"), countryCode);
            if (decoys.Count >= 3)
            {
                questions.Add(new RatedQuizQuestion(AiQuizQuestionKind.Country, IsoCountries.NameOf(countryCode), [.. decoys.Take(3)], countryDifficulty)
                {
                    HowToTell = ReadTell(fields.GetValueOrDefault("Country tell")),
                    DecoyNotes = ReadDecoyNotes(fields.GetValueOrDefault("Country why not"), [.. decoys.Take(3)], countryNames: true)
                });
            }
        }

        if (!regionShown && ReadDifficulty(fields.GetValueOrDefault("Region")) is { } regionDifficulty
            && ReadChoices(fields.GetValueOrDefault("Region answer"), fields.GetValueOrDefault("Region wrong")) is { } region)
        {
            questions.Add(new RatedQuizQuestion(AiQuizQuestionKind.Region, region.Answer, region.Decoys, regionDifficulty)
            {
                HowToTell = ReadTell(fields.GetValueOrDefault("Region tell")),
                DecoyNotes = ReadDecoyNotes(fields.GetValueOrDefault("Region why not"), region.Decoys, countryNames: false)
            });
        }

        if (ReadDifficulty(fields.GetValueOrDefault("Clue")) is { } clueDifficulty
            && ReadChoices(fields.GetValueOrDefault("Clue answer"), fields.GetValueOrDefault("Clue wrong")) is { } clue)
        {
            questions.Add(new RatedQuizQuestion(AiQuizQuestionKind.Clue, clue.Answer, clue.Decoys, clueDifficulty)
            {
                HowToTell = ReadTell(fields.GetValueOrDefault("Clue tell")),
                DecoyNotes = ReadDecoyNotes(fields.GetValueOrDefault("Clue why not"), clue.Decoys, countryNames: false)
            });
        }

        var withheld = new List<string>();
        var placesUnchecked = false;

        if (isMap)
        {
            Withhold(questions, withheld, "a map", _ => true);
        }
        else if (QuizPictureText.NamedPlace(text, countryCode, places, IsoCountries.Gazetteer) is { } named)
        {
            Withhold(questions, withheld, $"its writing names {named}", _ => true);
        }
        else if (text is not null)
        {
            // Writing that names no country may still name a town: unknown until the towns can be read.
            placesUnchecked = places.IsEmpty && questions.Count > 0;
            Withhold(questions, withheld, "its writing spells out the region", question =>
                question.Kind == AiQuizQuestionKind.Region && QuizPictureText.SpellsOut(text, question.Answer, wholeName: true));
            Withhold(questions, withheld, "its writing spells out the clue", question =>
                question.Kind == AiQuizQuestionKind.Clue && QuizPictureText.SpellsOut(text, question.Answer, wholeName: false));
        }

        if (hasInsetMap)
        {
            // Said even when there was nothing to remove: a model told of the map writes no such question.
            questions.RemoveAll(question => ToldByAnInsetMap.Contains(question.Kind));
            withheld.Add(InsetMapReason);
        }

        // What the guide's words teach decides what is asked: "Which country?" of a guy-wire the guide
        // places in northern Honshu tests nothing it says. A reply without a lesson prefers the region.
        var regional = lesson == QuizLesson.Region
                       || (lesson is null && questions.Any(question => question.Kind == AiQuizQuestionKind.Region));
        if (lesson == QuizLesson.Neither)
        {
            Withhold(questions, withheld, "the guide's words tell no place", _ => true);
        }
        else if (regional)
        {
            Withhold(questions, withheld, "the guide's clue is regional", question => question.Kind == AiQuizQuestionKind.Country);
        }
        else if (lesson == QuizLesson.Country)
        {
            Withhold(questions, withheld, "the guide's clue is country-wide", question => question.Kind == AiQuizQuestionKind.Region);
        }

        return new QuizRating(questions, true)
        {
            IsMap = isMap,
            HasInsetMap = hasInsetMap,
            Topic = AiQuizTopics.Parse(fields.GetValueOrDefault("Topic")) ?? AiQuizTopic.Other,
            PictureText = text,
            Lesson = lesson,
            Withheld = withheld,
            PlacesUnchecked = placesUnchecked && questions.Count > 0
        };
    }

    /// <summary>Removes the questions that match, and says why when any was removed.</summary>
    private static void Withhold(List<RatedQuizQuestion> questions, List<string> withheld, string reason, Func<RatedQuizQuestion, bool> matches)
    {
        if (questions.RemoveAll(question => matches(question)) > 0)
        {
            withheld.Add(reason);
        }
    }

    /// <summary>
    /// Every "Label: value" line, the first of each label kept. A line that is no label of the form
    /// continues the field before it when that is "Text" or a "why not", so writing copied over several
    /// lines stays with "Text" and a wrong answer per line stays with its question.
    /// </summary>
    private static Dictionary<string, string> ReadFields(string reply)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (var raw in reply.Split('\n'))
        {
            var line = Markup().Replace(raw, string.Empty).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (Field().Match(line) is { Success: true } field
                && Spaces().Replace(field.Groups["key"].Value.Trim(), " ") is var key
                && Labels.Contains(key))
            {
                current = fields.TryAdd(key, field.Groups["value"].Value.Trim()) ? key : null;
            }
            else if (current is not null
                     && (string.Equals(current, "Text", StringComparison.OrdinalIgnoreCase)
                         || current.EndsWith("why not", StringComparison.OrdinalIgnoreCase)))
            {
                fields[current] = $"{fields[current]}; {line}";
            }
        }

        return fields;
    }

    /// <summary>The labels of the reply's form.</summary>
    // Stryker disable once all : lookup data
    private static readonly HashSet<string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Map", "Inset map", "Text", "Topic", "Country shown", "Region shown", "Lesson", "Country", "Country wrong", "Region",
        "Region answer", "Region wrong", "Clue", "Clue answer", "Clue wrong", "Country tell", "Region tell", "Clue tell",
        "Country why not", "Region why not", "Clue why not"
    };

    /// <summary>Longest "why not" line kept (#584), its wrong answer left out.</summary>
    public const int MaxDecoyNoteLength = 140;

    /// <summary>
    /// "Latvia: white reflectors; Finland: no" as one line per wrong answer, in the order of
    /// <paramref name="decoys"/>: a line is kept only when it names one of them, so a line about something
    /// else is never shown under the wrong answer. Empty when none is kept.
    /// </summary>
    /// <param name="countryNames">Whether the wrong answers are countries, matched by any of their names.</param>
    private static IReadOnlyList<string> ReadDecoyNotes(string? value, IReadOnlyList<string> decoys, bool countryNames)
    {
        var notes = new string[decoys.Count];
        Array.Fill(notes, string.Empty);
        foreach (var part in (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var named = Option(part[..colon]);
            var index = named is null ? -1 : IndexOfDecoy(named, decoys, countryNames);
            var note = ReadTell(part[(colon + 1)..]);
            if (index < 0 || notes[index].Length > 0 || note is null || note.Length > MaxDecoyNoteLength)
            {
                continue;
            }

            notes[index] = note;
        }

        return notes.Any(note => note.Length > 0) ? notes : [];
    }

    private static int IndexOfDecoy(string named, IReadOnlyList<string> decoys, bool countryNames)
    {
        var bare = LeadingEnumeration().Replace(named, string.Empty).Trim();
        for (var i = 0; i < decoys.Count; i++)
        {
            if (string.Equals(decoys[i], bare, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        if (countryNames && IsoCountries.Resolve(bare, IsoCountries.Gazetteer) is { } code)
        {
            for (var i = 0; i < decoys.Count; i++)
            {
                if (string.Equals(IsoCountries.Resolve(decoys[i], IsoCountries.Gazetteer), code, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    /// <summary>Longest "how to tell" line kept (#583); a longer one is no short line and is dropped.</summary>
    public const int MaxTellLength = 160;

    /// <summary>A "how to tell" line as shown: one line, a capital first, a full stop last; null for "no" or one too long.</summary>
    private static string? ReadTell(string? value)
    {
        var flat = Spaces().Replace(value ?? string.Empty, " ").Trim().Trim('"', '“', '”', '\'', '-', '–', '—', ' ').Trim();
        var bare = flat.TrimEnd('.').Trim();
        if (bare.Length == 0 || flat.Length > MaxTellLength || NoText().IsMatch(bare)
            || bare.Equals("no", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var capitalised = char.IsLower(flat[0])
            ? string.Concat(char.ToUpper(flat[0], CultureInfo.InvariantCulture).ToString(), flat[1..])
            : flat;
        return capitalised.EndsWith('.') || capitalised.EndsWith('!') || capitalised.EndsWith('?') ? capitalised : $"{capitalised}.";
    }

    /// <summary>The writing copied off the picture; null for "none" and the like.</summary>
    private static string? ReadText(string? value)
    {
        var flat = Spaces().Replace(value ?? string.Empty, " ").Trim().Trim(';', ' ', '"', '“', '”', '\'');
        var bare = flat.TrimEnd('.').Trim();
        return bare.Length == 0 || NoText().IsMatch(bare) ? null : flat;
    }

    private static QuizLesson? ReadLesson(string? value) =>
        FirstWord().Match(value ?? string.Empty).Value.ToLowerInvariant() switch
        {
            "country" => QuizLesson.Country,
            "region" => QuizLesson.Region,
            "neither" or "none" or "no" or "nothing" => QuizLesson.Neither,
            _ => null
        };

    private static bool IsYes(string? value) =>
        value is not null && value.TrimStart().StartsWith("yes", StringComparison.OrdinalIgnoreCase);

    private static AiQuizDifficulty? ReadDifficulty(string? value)
    {
        var word = FirstWord().Match(value ?? string.Empty).Value.ToLowerInvariant();
        return word switch
        {
            "easy" => AiQuizDifficulty.Easy,
            "medium" => AiQuizDifficulty.Medium,
            "hard" => AiQuizDifficulty.Hard,
            _ => null
        };
    }

    /// <summary>The countries named, as their table names, each once and never the right answer.</summary>
    private static List<string> ReadCountries(string? value, string countryCode)
    {
        var codes = new List<string>(3);
        foreach (var part in Split(value))
        {
            var code = IsoCountries.Resolve(part, IsoCountries.Gazetteer);
            if (code is not null
                && !string.Equals(code, countryCode, StringComparison.OrdinalIgnoreCase)
                && !codes.Contains(code, StringComparer.OrdinalIgnoreCase))
            {
                codes.Add(code);
            }
        }

        return [.. codes.Select(IsoCountries.NameOf)];
    }

    /// <summary>A right answer and three distinct wrong ones, each short enough for a button; null when the model wrote fewer.</summary>
    private static (string Answer, IReadOnlyList<string> Decoys)? ReadChoices(string? answer, string? wrong)
    {
        var right = Option(answer);
        if (right is null)
        {
            return null;
        }

        var decoys = new List<string>(3);
        foreach (var part in Split(wrong))
        {
            var decoy = Option(part);
            if (decoy is not null
                && !string.Equals(decoy, right, StringComparison.OrdinalIgnoreCase)
                && !decoys.Contains(decoy, StringComparer.OrdinalIgnoreCase))
            {
                decoys.Add(decoy);
            }
        }

        return decoys.Count >= 3 ? (right, decoys.Take(3).ToList()) : null;
    }

    /// <summary>An answer as a button shows it: one line, no trailing full stop, a capital first; null when empty or too long.</summary>
    private static string? Option(string? value)
    {
        var flat = Spaces().Replace(value ?? string.Empty, " ").Trim().Trim('"', '“', '”', '\'').TrimEnd('.').Trim();
        if (flat.Length == 0 || flat.Length > MaxOptionLength || flat.Equals("no", StringComparison.OrdinalIgnoreCase)
            || flat.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return char.IsLower(flat[0])
            ? string.Concat(char.ToUpper(flat[0], CultureInfo.InvariantCulture).ToString(), flat[1..])
            : flat;
    }

    private static IEnumerable<string> Split(string? value) =>
        (value ?? string.Empty).Split([';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(part => part.Contains(',', StringComparison.Ordinal) && !value!.Contains(';', StringComparison.Ordinal)
                ? part.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [part])
            .Select(part => LeadingEnumeration().Replace(part, string.Empty));

    private static string Flatten(string text, int maxLength)
    {
        var flat = Spaces().Replace(text, " ").Trim();
        return flat.Length <= maxLength ? flat : $"{flat[..maxLength].TrimEnd()}…";
    }

    /// <summary>"Country: hard", "- **Region answer:** Northeast" — a label and its value.</summary>
    [GeneratedRegex(@"^[\-\*•\d\.\)\s]*(?<key>[A-Za-z][A-Za-z ]{1,20}?)\s*:\s*(?<value>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    [GeneratedRegex(@"\*\*|__|`", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[A-Za-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex FirstWord();

    /// <summary>"none", "no text", "n/a", "-": the model saw no writing.</summary>
    [GeneratedRegex(@"^(?:none|no|nothing|no text|no writing|n/?a|-+|—)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NoText();

    /// <summary>"1. ", "a) ", "- " in front of a listed answer.</summary>
    [GeneratedRegex(@"^(?:\d+[\.\)]|[a-c][\.\)]|[\-•])\s*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LeadingEnumeration();
}
