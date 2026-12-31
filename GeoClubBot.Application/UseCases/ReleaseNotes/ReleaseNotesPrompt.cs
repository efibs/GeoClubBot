using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>What the AI is given to write a release's notes from (#573).</summary>
/// <param name="FromVersion">The release the changes are counted from.</param>
/// <param name="ToVersion">The release the notes announce.</param>
public sealed record ReleaseNotesRequest(
    string FromVersion,
    string ToVersion,
    ReleaseChangeSet Changes,
    BotFeatureOverview Features);

/// <summary>The notes as the AI wrote them, section by section; <see cref="ReleaseNotesText"/> renders them.</summary>
public sealed record ReleaseNotesContent(
    string? Intro,
    IReadOnlyList<string> New,
    IReadOnlyList<string> Improved,
    IReadOnlyList<string> Fixed,
    IReadOnlyList<string> BehindTheScenes)
{
    public int ItemCount => New.Count + Improved.Count + Fixed.Count + BehindTheScenes.Count;
}

/// <summary>
/// What the AI is asked for a release's notes, and what is made of its reply (#573). Pure, so the prompt
/// and every check on the reply are pinned by tests.
///
/// The notes are for members who play GeoGuessr and use the bot's commands, not for its developers, while
/// everything the bot can read about a change was written by and for developers: pull requests that name
/// classes, settings and tests. The issues a pull request closes are the exception, usually a member's or
/// an admin's own words, so they are given first. Dependency updates are never given one by one, only
/// counted, so they cannot become items of their own.
/// </summary>
public static partial class ReleaseNotesPrompt
{
    /// <summary>A little room to word things, little room to invent.</summary>
    public const double Temperature = 0.3;

    /// <summary>Most of a pull request's description given, when there are few changes.</summary>
    public const int MaxPullRequestCharacters = 1_800;

    /// <summary>Most of an issue's text given, when there are few changes.</summary>
    public const int MaxIssueCharacters = 900;

    /// <summary>Longest item kept; a longer one is cut at a word.</summary>
    public const int MaxItemLength = 300;

    /// <summary>Longest intro kept.</summary>
    public const int MaxIntroLength = 400;

    /// <summary>Issues given per change, at most.</summary>
    private const int MaxIssuesPerChange = 3;

    public const string SystemPrompt = """
        You write the release notes of a Discord bot for the members of a GeoGuessr club community. Most of
        them are not programmers: they play GeoGuessr and use the bot's slash commands in Discord. You are
        given the changes in this update as the developers described them: each pull request's title and
        description, and the issues it closes, which a member or an admin usually wrote in plain words.

        Write the notes for these members:
        - Say what changed for them: what they can do now, what works better, what no longer goes wrong.
          Leave out how it was done: code, class and setting names, libraries, tests, the database, servers,
          AI model names, pull request and issue numbers.
        - Leave out every change members would never notice (build and test pipelines, refactoring, logging,
          documentation, developer tools). Sum up those and the dependency updates in one line under
          BEHIND THE SCENES, such as "Updated dependencies and made small technical improvements."
        - Leave out changes to the features listed as turned off on this server.
        - One short sentence per item, two at most. Put changes that belong together into one item. Most
          important first.
        - Write a command exactly as the list of commands has it, with its slash (/random country). Never
          invent a command, a feature or a detail the changes do not describe.
        - A change only admins see: mention it only when members notice the result.
        - English, friendly and plain, no exaggeration. No headings of your own, no links, no @mentions.

        Reply in exactly this form and nothing else:

        INTRO: <one or two friendly sentences on the highlights of this update>
        NEW:
        - <a new feature or command>
        IMPROVED:
        - <something that works better or does more>
        FIXED:
        - <something that no longer goes wrong>
        BEHIND THE SCENES:
        - <one line summing up what members would not notice>

        Write "- none" under a heading when nothing belongs there.
        """;

    public static IReadOnlyList<AiChatMessage> BuildMessages(ReleaseNotesRequest request, int maxChangeCharacters)
    {
        ArgumentNullException.ThrowIfNull(request);
        return [AiChatMessage.System(SystemPrompt), AiChatMessage.User(BuildUserText(request, maxChangeCharacters))];
    }

    /// <param name="maxChangeCharacters">
    /// Most the changes' descriptions may take together (<c>ReleaseNotes:Ai:MaxChangeCharacters</c>). Each
    /// change keeps a few sentences however many there are.
    /// </param>
    public static string BuildUserText(ReleaseNotesRequest request, int maxChangeCharacters)
    {
        ArgumentNullException.ThrowIfNull(request);

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Update: {request.FromVersion} → {request.ToVersion}\n\n");

        var commands = request.Features.Commands;
        if (commands.Count > 0)
        {
            text.Append("Commands on this server (\"admins\": only admins can run it):\n");
            text.Append(string.Join(", ", commands.Select(command =>
                command.AdminsOnly ? $"/{command.Path} (admins)" : $"/{command.Path}")));
            text.Append("\n\n");
        }

        var turnedOff = request.Features.TurnedOff;
        if (turnedOff.Count > 0)
        {
            text.Append("Features turned off on this server (leave their changes out):\n");
            foreach (var feature in turnedOff)
            {
                text.Append("- ").Append(feature.Title).Append(": ").Append(feature.Summary).Append('\n');
            }

            text.Append('\n');
        }

        var dependencyUpdates = request.Changes.DependencyUpdates;
        text.Append(dependencyUpdates switch
        {
            0 => "Dependency updates: none.\n\n",
            1 => "Dependency updates: 1 (count it only within the one line under BEHIND THE SCENES).\n\n",
            _ => string.Create(CultureInfo.InvariantCulture,
                $"Dependency updates: {dependencyUpdates} (count them only within the one line under BEHIND THE SCENES).\n\n")
        });

        var changes = request.Changes.Changes;
        if (changes.Count == 0)
        {
            text.Append("Changes: none besides the dependency updates.\n");
            return text.ToString();
        }

        // Share the room out evenly, so a release with many changes still shows each of them.
        var perChange = maxChangeCharacters / changes.Count;
        var pullRequestRoom = Math.Clamp(perChange * 2 / 3, 200, MaxPullRequestCharacters);
        var issueRoom = Math.Clamp(perChange / 3, 120, MaxIssueCharacters);

        text.Append("Changes:\n");
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i];
            text.Append(CultureInfo.InvariantCulture, $"\n### Change {i + 1}: {CleanTitle(change.Title)}\n");

            foreach (var issue in change.ClosedIssues.Take(MaxIssuesPerChange))
            {
                text.Append("Issue it closes: ").Append(CleanTitle(issue.Title)).Append('\n');
                var issueText = PullRequestText.Condense(issue.Body, issueRoom);
                if (issueText.Length > 0)
                {
                    text.Append("Issue text:\n").Append(issueText).Append('\n');
                }
            }

            var description = PullRequestText.Condense(change.Body, pullRequestRoom);
            if (description.Length > 0)
            {
                text.Append(change.PullRequestNumber is null ? "Commit message:\n" : "Pull request description:\n")
                    .Append(description)
                    .Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// A title without the issue and pull request numbers GitHub and the developers append: "Tell members why
    /// a command failed (#568) (#570)" → "Tell members why a command failed".
    /// </summary>
    public static string CleanTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var text = Whitespace().Replace(NumberReference().Replace(title, " "), " ");
        return SpaceBeforePunctuation().Replace(text, "${mark}").Trim();
    }

    /// <summary>The notes in the reply, or null when it is not the form asked for: no item under any heading.</summary>
    public static ReleaseNotesContent? Parse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return null;
        }

        var text = Thinking().Replace(reply, string.Empty);
        string? intro = null;
        var sections = new Dictionary<Section, List<string>>
        {
            [Section.New] = [],
            [Section.Improved] = [],
            [Section.Fixed] = [],
            [Section.BehindTheScenes] = []
        };
        Section? current = null;

        foreach (var rawLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            var heading = HeadingLine().Match(line);
            if (heading.Success)
            {
                current = SectionOf(heading.Groups["name"].Value);
                var rest = heading.Groups["rest"].Value.Trim();
                if (current == Section.Intro)
                {
                    intro = Join(intro, rest);
                }
                else if (current is { } section && rest.Length > 0)
                {
                    AddItem(sections[section], rest);
                }

                continue;
            }

            switch (current)
            {
                case null:
                    continue;
                case Section.Intro:
                    intro = Join(intro, Bullet().Match(line) is { Success: true } introBullet ? introBullet.Groups["item"].Value : line);
                    continue;
            }

            var items = sections[current.Value];
            var bullet = Bullet().Match(line);
            if (bullet.Success)
            {
                AddItem(items, bullet.Groups["item"].Value);
            }
            else if (items.Count > 0)
            {
                // A sentence wrapped onto a line of its own still belongs to the item above it.
                items[^1] = Clean(items[^1] + " " + line, MaxItemLength);
            }
            else
            {
                AddItem(items, line);
            }
        }

        var content = new ReleaseNotesContent(
            string.IsNullOrWhiteSpace(intro) ? null : Clean(intro, MaxIntroLength),
            sections[Section.New],
            sections[Section.Improved],
            sections[Section.Fixed],
            sections[Section.BehindTheScenes]);

        return content.ItemCount == 0 ? null : content;
    }

    private enum Section
    {
        Intro,
        New,
        Improved,
        Fixed,
        BehindTheScenes
    }

    private static Section SectionOf(string name) => name.ToUpperInvariant() switch
    {
        "INTRO" => Section.Intro,
        "NEW" => Section.New,
        "IMPROVED" => Section.Improved,
        "FIXED" => Section.Fixed,
        _ => Section.BehindTheScenes
    };

    private static void AddItem(List<string> items, string item)
    {
        var cleaned = Clean(item, MaxItemLength);
        if (cleaned.Length == 0 || IsNothing(cleaned))
        {
            return;
        }

        items.Add(cleaned);
    }

    private static bool IsNothing(string item) =>
        item.TrimEnd('.', '!').Trim().ToLowerInvariant() is "none" or "n/a" or "nothing" or "-" or "no changes";

    private static string Join(string? first, string next) =>
        string.IsNullOrWhiteSpace(first) ? next : $"{first} {next}";

    /// <summary>
    /// Takes out what must never reach members from a model's words: pings, links' addresses, the model's own
    /// headings and stray bold markers, then cuts what is too long.
    /// </summary>
    private static string Clean(string text, int maxLength)
    {
        var cleaned = MarkdownLink().Replace(text, "${label}");
        cleaned = UserMention().Replace(cleaned, string.Empty);
        cleaned = cleaned.Replace("@everyone", "everyone", StringComparison.OrdinalIgnoreCase)
            .Replace("@here", "here", StringComparison.OrdinalIgnoreCase);
        cleaned = LeadingHashes().Replace(cleaned, string.Empty);
        cleaned = Whitespace().Replace(cleaned, " ").Trim();
        if (cleaned.StartsWith("**", StringComparison.Ordinal) && cleaned.EndsWith("**", StringComparison.Ordinal) && cleaned.Length > 4
            && !cleaned[2..^2].Contains("**", StringComparison.Ordinal))
        {
            cleaned = cleaned[2..^2].Trim();
        }

        return PullRequestText.Shorten(cleaned, maxLength);
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Thinking();

    /// <summary>
    /// A heading of the form asked for, however the model dressed it up: "BEHIND THE SCENES:", "**New:**",
    /// "### ✨ Fixed", "Intro: …". Without a colon it must stand alone on its line, so an item starting
    /// "New command …" is never taken for one.
    /// </summary>
    [GeneratedRegex(@"^(?:[#>*_\s]|\p{So}|\p{Sk}|️|\p{Cs})*(?<name>intro|new|improved|fixed|behind[ -]the[ -]scenes)(?:\s*\**\s*:\s*\**\s*(?<rest>.*)|\s*\**\s*)$", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^(?:[-*•‣–]|\d{1,2}[.)])\s+(?<item>.+)$")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"\[(?<label>[^\]]+)\]\((?:https?://|<)[^)]*\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"<@[!&]?\d+>")]
    private static partial Regex UserMention();

    [GeneratedRegex(@"^#+\s*")]
    private static partial Regex LeadingHashes();

    [GeneratedRegex(@"\(\s*#\d+\s*\)")]
    private static partial Regex NumberReference();

    /// <summary>What removing "(#555)" from "explain it (#555)." leaves before the full stop.</summary>
    [GeneratedRegex(@"\s+(?<mark>[.,;:!?])")]
    private static partial Regex SpaceBeforePunctuation();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
