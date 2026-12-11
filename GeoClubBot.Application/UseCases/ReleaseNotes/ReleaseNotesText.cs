using System.Globalization;
using System.Text;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>
/// The notes' text as members read it and admins edit it (#573): a short intro, then the sections that have
/// something in them. Discord markdown, at most <see cref="MaxLength"/> characters, which fits both an embed
/// and the Edit form's text field. Pure.
/// </summary>
public static class ReleaseNotesText
{
    /// <summary>Discord's limit for a form's text field; an embed's description takes 4096.</summary>
    public const int MaxLength = 4000;

    public const string NewHeading = "### ✨ New";
    public const string ImprovedHeading = "### 🛠️ Improved";
    public const string FixedHeading = "### 🐛 Fixed";
    public const string BehindTheScenesHeading = "### 📦 Behind the scenes";
    public const string ChangesHeading = "### 🛠️ Changes";

    /// <summary>The intro when the AI wrote none.</summary>
    public const string DefaultIntro = "Here's what's new in this update.";

    /// <summary>The line that stands for dependency updates when the AI gave them none.</summary>
    public const string DependencyLine = "Updated dependencies and made small technical improvements.";

    /// <summary>Renders what the AI wrote; a dependency update the AI left unmentioned still gets its line.</summary>
    public static string Render(ReleaseNotesContent content, int dependencyUpdates)
    {
        ArgumentNullException.ThrowIfNull(content);

        var behindTheScenes = content.BehindTheScenes.Count == 0 && dependencyUpdates > 0
            ? [DependencyLine]
            : content.BehindTheScenes.ToList();

        var sections = new List<(string Heading, List<string> Items)>
        {
            (NewHeading, content.New.ToList()),
            (ImprovedHeading, content.Improved.ToList()),
            (FixedHeading, content.Fixed.ToList()),
            (BehindTheScenesHeading, behindTheScenes)
        };

        return Fit(content.Intro ?? DefaultIntro, sections);
    }

    /// <summary>
    /// The notes the bot writes alone when the AI could not: the changes' titles under one heading, and the
    /// dependency updates counted. Admins are meant to edit it before publishing.
    /// </summary>
    public static string TitleList(ReleaseChangeSet changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        var titles = changes.Changes
            .Select(change => Sentence(ReleaseNotesPrompt.CleanTitle(change.Title)))
            .Where(title => title.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var behindTheScenes = changes.DependencyUpdates switch
        {
            0 => new List<string>(),
            1 => ["Updated a dependency."],
            var count => [string.Create(CultureInfo.InvariantCulture, $"Updated dependencies ({count} updates).")]
        };

        var intro = titles.Count switch
        {
            0 when behindTheScenes.Count > 0 => "This update keeps the bot up to date behind the scenes.",
            0 => "This update brings small technical improvements behind the scenes.",
            _ => "Here's what changed in this update."
        };

        return Fit(intro, [(ChangesHeading, titles), (BehindTheScenesHeading, behindTheScenes)]);
    }

    /// <summary>
    /// Joins the intro and the sections; while that is too long, drops items from the end, the least important
    /// section first, and says how many were left out.
    /// </summary>
    private static string Fit(string intro, List<(string Heading, List<string> Items)> sections)
    {
        var dropped = 0;
        while (true)
        {
            var text = Join(intro, sections, dropped);
            if (text.Length <= MaxLength)
            {
                return text;
            }

            // The last section with more than one item gives one up; Behind the scenes, then Fixed, and so on.
            var donor = sections.LastOrDefault(section => section.Items.Count > 1);
            if (donor.Items is null)
            {
                return PullRequestText.Shorten(text, MaxLength);
            }

            donor.Items.RemoveAt(donor.Items.Count - 1);
            dropped++;
        }
    }

    private static string Join(string intro, List<(string Heading, List<string> Items)> sections, int dropped)
    {
        var text = new StringBuilder(intro.Trim());
        foreach (var (heading, items) in sections)
        {
            if (items.Count == 0)
            {
                continue;
            }

            text.Append("\n\n").Append(heading);
            foreach (var item in items)
            {
                text.Append("\n- ").Append(item);
            }
        }

        if (dropped > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n\n-# …and {dropped} more {(dropped == 1 ? "change" : "changes")}.");
        }

        return text.ToString();
    }

    /// <summary>A title as a sentence: capitalised, without a trailing full stop doubled.</summary>
    private static string Sentence(string title)
    {
        var text = title.Trim().TrimEnd('.').TrimEnd();
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
