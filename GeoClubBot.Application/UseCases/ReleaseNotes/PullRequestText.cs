using System.Text;
using System.Text.RegularExpressions;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>
/// Shortens a pull request's or an issue's description to what says what changed, for the release notes'
/// prompt (#573). The descriptions here run to a few thousand characters, most of it how the change was
/// tested and deployed, code and logs: none of it tells a member anything, and all of it costs the model's
/// attention. Pure, so what is kept is pinned by tests.
/// </summary>
public static partial class PullRequestText
{
    /// <summary>Sections that tell how a change was made sure of or shipped, never what it does.</summary>
    private static readonly string[] SkippedSections =
    [
        "test", "tests", "testing", "tested", "how to test", "verification", "deploy", "deployment", "deploying",
        "checklist", "screenshots", "notes for reviewers", "review notes", "migration", "rollout"
    ];

    public static string Condense(string? markdown, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var text = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        text = HtmlComment().Replace(text, string.Empty);
        text = FencedCode().Replace(text, string.Empty);
        text = Image().Replace(text, string.Empty);

        var kept = new List<string>();
        var skipping = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (HeadingText(line) is { } heading)
            {
                skipping = IsSkipped(heading);
                if (!skipping)
                {
                    kept.Add(line);
                }

                continue;
            }

            if (skipping || IsNoise(line))
            {
                continue;
            }

            kept.Add(line);
        }

        return Shorten(CollapseBlankLines(DropEmptySections(kept)), maxLength);
    }

    /// <summary>Cuts at a line or word before <paramref name="maxLength"/>, marking the cut.</summary>
    public static string Shorten(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var cut = text[..Math.Max(1, maxLength - 1)];
        var boundary = Math.Max(cut.LastIndexOf('\n'), cut.LastIndexOf(' '));
        if (boundary > maxLength / 2)
        {
            cut = cut[..boundary];
        }

        return cut.TrimEnd() + "…";
    }

    /// <summary>The words of a Markdown heading, or of a line that is bold and nothing else (as issue templates write them).</summary>
    private static string? HeadingText(string line)
    {
        var match = Heading().Match(line);
        if (match.Success)
        {
            return match.Groups["text"].Value;
        }

        match = BoldLine().Match(line);
        return match.Success ? match.Groups["text"].Value : null;
    }

    private static bool IsSkipped(string heading)
    {
        var words = heading.Trim().TrimEnd(':', '.', '?').Trim().ToLowerInvariant();
        return SkippedSections.Any(section => words == section || words.StartsWith(section + " ", StringComparison.Ordinal));
    }

    private static bool IsNoise(string line)
    {
        var trimmed = line.Trim();
        return trimmed is "-" or "\\-" or "—" or "n/a" or "N/A"
               || trimmed.StartsWith("🤖 Generated with", StringComparison.Ordinal)
               || trimmed.StartsWith("Co-Authored-By:", StringComparison.OrdinalIgnoreCase)
               || ClosesLine().IsMatch(trimmed);
    }

    /// <summary>Leaves out a heading with nothing under it, such as an issue template's unanswered question.</summary>
    private static List<string> DropEmptySections(List<string> lines)
    {
        var result = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (HeadingText(lines[i]) is not null)
            {
                var next = i + 1;
                while (next < lines.Count && string.IsNullOrWhiteSpace(lines[next]))
                {
                    next++;
                }

                if (next >= lines.Count || HeadingText(lines[next]) is not null)
                {
                    continue;
                }
            }

            result.Add(lines[i]);
        }

        return result;
    }

    private static string CollapseBlankLines(List<string> lines)
    {
        var text = new StringBuilder();
        var blank = true;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (!blank)
                {
                    text.Append('\n');
                }

                blank = true;
                continue;
            }

            text.Append(line).Append('\n');
            blank = false;
        }

        return text.ToString().Trim();
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"^[ \t]*(```|~~~).*?^[ \t]*\1[^\n]*$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(?<text>.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*\*\*(?<text>[^*]+)\*\*\s*:?\s*$")]
    private static partial Regex BoldLine();

    [GeneratedRegex(@"^(?:(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\s*:?\s+#\d+[,. ]*)+$", RegexOptions.IgnoreCase)]
    private static partial Regex ClosesLine();
}
