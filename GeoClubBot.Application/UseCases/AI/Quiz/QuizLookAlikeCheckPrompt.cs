using System.Text;
using UseCases.OutputPorts.AI;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>What the vision model said of a composed "which one is from X" picture (#580).</summary>
/// <param name="Understood">Whether the reply was in the asked form; one that is not counts as a no.</param>
/// <param name="SameKind">Whether all four show the same kind of thing.</param>
/// <param name="GivenAway">Whether any picture names its own country, by writing, a flag or a map.</param>
public sealed record QuizLookAlikeVerdict(bool Understood, bool SameKind, bool GivenAway)
{
    public bool Fits => Understood && SameKind && !GivenAway;
}

/// <summary>The one request that checks a composed "which one is from X" picture fits (#580). Pure.</summary>
public static class QuizLookAlikeCheckPrompt
{
    public const double Temperature = 0.1;

    public const int MaxReplyTokens = 400;

    private const string SystemPrompt = """
        You check questions for a GeoGuessr quiz. The picture shows four photos from community guides, lettered
        A to D, each from a different country. Players will be asked which one is from a given country, so the
        four must show the same kind of thing (all bollards, all utility poles, all road signs, all licence
        plates…), and no photo may give its country away by itself: no country name, flag, country outline or
        map (a small one set into a corner counts), and no place name written on it. Reply only in the form asked.
        """;

    public static IReadOnlyList<AiChatMessage> BuildMessages(string image, IReadOnlyList<string> countries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        ArgumentNullException.ThrowIfNull(countries);

        var text = new StringBuilder();
        for (var index = 0; index < countries.Count; index++)
        {
            text.Append((char)('A' + index)).Append(" is from ").AppendLine(countries[index]);
        }

        text.AppendLine();
        text.AppendLine("Answer in exactly this form, one line each, nothing else:");
        text.AppendLine("Same kind: yes or no (do all four show the same kind of thing?)");
        text.AppendLine("Given away: yes or no (does any photo name, flag or map its own country, or show a place name?)");
        return [AiChatMessage.System(SystemPrompt), AiChatMessage.User(text.ToString(), [image])];
    }

    public static QuizLookAlikeVerdict Parse(string? reply)
    {
        bool? same = null;
        bool? givenAway = null;
        foreach (var raw in (reply ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim().TrimStart('-', '*', ' ').Replace("**", string.Empty, StringComparison.Ordinal);
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                continue;
            }

            var key = line[..colon].Trim().ToLowerInvariant();
            var value = YesOrNo(line[(colon + 1)..]);
            if (key == "same kind")
            {
                same = value;
            }
            else if (key == "given away")
            {
                givenAway = value;
            }
        }

        return same is { } s && givenAway is { } g ? new QuizLookAlikeVerdict(true, s, g) : new QuizLookAlikeVerdict(false, false, true);
    }

    private static bool? YesOrNo(string value)
    {
        var word = value.Trim().TrimEnd('.', '!').Split(' ', 2)[0].ToLowerInvariant();
        return word switch
        {
            "yes" => true,
            "no" => false,
            _ => null
        };
    }
}
