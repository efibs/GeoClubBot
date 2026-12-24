using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.Tools;

namespace UseCases.UseCases.AI.ClueOfTheDay;

/// <summary>
/// The other pictures a guide shows with a clue's words (#606). A guide often sets two pictures under one
/// paragraph, "an image of the location and where it is located": a screenshot, then a map. Each is a
/// chunk of its own in the index, carrying the same words, and a random draw brings only one of them. A
/// search collapses such copies into one excerpt with all their pictures; this does the same for a draw.
/// Pure.
/// </summary>
public static class ClueCompanions
{
    /// <summary>
    /// <paramref name="clue"/> with the pictures of <paramref name="guideChunks"/> that stand with it — the
    /// same link, section and words, in the guide's order — as its extra pictures, and their ids merged in.
    /// </summary>
    public static KnowledgeHit Join(KnowledgeHit clue, IReadOnlyList<KnowledgeHit> guideChunks)
    {
        ArgumentNullException.ThrowIfNull(clue);
        ArgumentNullException.ThrowIfNull(guideChunks);

        var words = Flatten(clue.Text);
        if (clue.ImageUrl is null || words.Length == 0)
        {
            return clue;
        }

        var companions = guideChunks
            .Where(chunk => chunk.Id != clue.Id
                            && chunk.Kind == KnowledgeChunkKind.Image
                            && !string.IsNullOrWhiteSpace(chunk.ImageUrl)
                            && string.Equals(chunk.SourceUrl, clue.SourceUrl, StringComparison.Ordinal)
                            && string.Equals(chunk.SectionPath, clue.SectionPath, StringComparison.Ordinal)
                            && string.Equals(Flatten(chunk.Text), words, StringComparison.OrdinalIgnoreCase))
            .OrderBy(chunk => chunk.LocalKey ?? string.Empty, GuideReader.NaturalKeyComparer.Instance)
            .ToList();

        return companions.Count == 0
            ? clue
            : clue with
            {
                ExtraImageUrls =
                [
                    .. clue.ExtraImageUrls.Concat(companions.Select(companion => companion.ImageUrl!))
                        .Where(url => !string.Equals(url, clue.ImageUrl, StringComparison.Ordinal))
                        .Distinct(StringComparer.Ordinal)
                ],
                MergedChunkIds = [.. clue.MergedChunkIds.Concat(companions.Select(companion => companion.Id)).Distinct()]
            };
    }

    private static string Flatten(string text) =>
        string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
}
