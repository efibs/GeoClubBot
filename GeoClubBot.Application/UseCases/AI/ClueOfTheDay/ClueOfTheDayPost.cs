using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.Conversations;

namespace UseCases.UseCases.AI.ClueOfTheDay;

/// <summary>
/// The clue as a post: shaped like an answer, so it is rendered and uploaded by the same code — the
/// heading, the guide's own words of the picture, the picture as [1], and the guide cited beneath.
/// A clue the vision check approved (#555) opens with the model's explanation, and the guide's words
/// follow as a quote, so what the guide itself says stays apart from what was written of it.
/// The other pictures the guide shows with the same words (<see cref="ClueCompanions"/>, #606) follow the
/// first under the same number. Pure, so the shape is pinned by a test.
/// </summary>
public static class ClueOfTheDayPost
{
    /// <summary>Written instead of a model's name under the post; the formatter leaves the "via" line out when it is empty.</summary>
    public const string NoModel = "";

    /// <param name="explanation">The vision check's explanation of the clue; null for a clue posted unchecked.</param>
    /// <param name="model">The model that wrote the explanation, named beneath the post as under an answer.</param>
    /// <param name="maxPictures">The most pictures attached; the clue's own always is.</param>
    public static AiAnswer Build(KnowledgeHit clue, string headingTemplate, int maxCharacters, string? explanation = null, string? model = null, int maxPictures = 1)
    {
        ArgumentNullException.ThrowIfNull(clue);

        var guide = string.IsNullOrWhiteSpace(clue.Title) ? "a community guide" : clue.Title.Trim();
        var label = SectionLabel.Clean(clue.SectionPath) is { Length: > 0 } section ? section : guide;

        var heading = (headingTemplate ?? string.Empty).Replace("{{guide}}", guide, StringComparison.OrdinalIgnoreCase).Trim();
        var words = Trim(clue.Text, maxCharacters);

        // Cited as [1], like a picture an answer attaches, so the embed and the source line read alike.
        var hasExplanation = !string.IsNullOrWhiteSpace(explanation);
        var body = hasExplanation
            ? $"{explanation!.Trim()}\n\n{Quote(words)} [1]"
            : $"{words} [1]";
        var text = string.IsNullOrWhiteSpace(heading) ? body : $"{heading}\n\n{body}";

        var hasPicture = clue.Kind == KnowledgeChunkKind.Image && !string.IsNullOrWhiteSpace(clue.ImageUrl);
        IReadOnlyList<string> pictures = hasPicture
            ? [.. new[] { clue.ImageUrl! }.Concat(clue.ExtraImageUrls).Distinct(StringComparer.Ordinal).Take(Math.Max(1, maxPictures))]
            : [];
        var caption = PictureCaption.Of(clue.Text, clue.SectionPath, clue.Title);

        return new AiAnswer(
            text,
            [.. pictures.Select((url, index) => new AiAnswerImage(1, url, clue.SourceUrl, label, index + 1, pictures.Count, caption))],
            [new AiAnswerSource(1, label, clue.SourceUrl, IsImage: hasPicture)],
            hasExplanation && !string.IsNullOrWhiteSpace(model) ? model.Trim() : NoModel,
            ConversationId: 0,
            Depth: 0,
            IsLongThread: false,
            RetrievedSourceUrls: [clue.SourceUrl],
            CitedSourceUrls: [clue.SourceUrl]);
    }

    /// <summary>The guide's words as a Discord quote, every line of them, headed so they read as the guide's.</summary>
    private static string Quote(string words)
    {
        var lines = words.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return string.Join('\n', new[] { "> *The guide:*" }.Concat(lines.Select(line => $"> {line}")));
    }

    /// <summary>The guide's words, whole up to the limit and cut at a sentence past it.</summary>
    private static string Trim(string text, int maxCharacters)
    {
        var flat = text.Trim();
        if (flat.Length <= maxCharacters)
        {
            return flat;
        }

        var cut = flat.LastIndexOfAny(['.', '!', '?'], maxCharacters - 1);
        if (cut >= maxCharacters / 2)
        {
            return flat[..(cut + 1)];
        }

        var word = flat.LastIndexOf(' ', maxCharacters - 1);
        return $"{flat[..(word > maxCharacters / 2 ? word : maxCharacters - 1)].TrimEnd()}…";
    }
}
