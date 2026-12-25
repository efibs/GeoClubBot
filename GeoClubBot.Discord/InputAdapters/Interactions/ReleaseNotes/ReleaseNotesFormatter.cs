using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Configuration;
using Constants;
using Discord;
using Entities;
using UseCases.UseCases.ReleaseNotes;

namespace GeoClubBot.Discord.InputAdapters.Interactions.ReleaseNotes;

/// <summary>The admins' draft: what it says, the notes as members would see them, and the buttons while undecided.</summary>
public sealed record ReleaseNotesDraftMessage(string Content, Embed? Embed, MessageComponent Components);

/// <summary>
/// Renders the release notes (#573): the members' post, and the admins' draft showing exactly that post above
/// its buttons. Pure, so both are pinned by snapshot tests.
/// </summary>
public static partial class ReleaseNotesFormatter
{
    private static readonly Color PublishedColor = new(0x22, 0xC5, 0x5E);
    private static readonly Color DraftColor = new(0xF5, 0x9E, 0x0B);
    private static readonly Color ClosedColor = new(0x6B, 0x72, 0x80);

    /// <summary>Discord's limit for an embed's description.</summary>
    private const int MaxDescriptionLength = 4096;

    /// <summary>The notes as members see them.</summary>
    /// <param name="commandPaths">Every slash command's full path ("random country"), so only real commands become mentions.</param>
    /// <param name="commandIds">Top-level command name → id in the server, for clickable mentions.</param>
    public static Embed Published(
        ReleaseAnnouncement notes,
        ReleaseNotesConfiguration settings,
        IReadOnlyCollection<string> commandPaths,
        IReadOnlyDictionary<string, ulong> commandIds) =>
        Notes(notes, settings, commandPaths, commandIds, PublishedColor);

    /// <summary>The draft as admins see it: its state, the notes as members would see them, and the buttons while undecided.</summary>
    public static ReleaseNotesDraftMessage Draft(
        ReleaseAnnouncement notes,
        ReleaseNotesConfiguration settings,
        IReadOnlyCollection<string> commandPaths,
        IReadOnlyDictionary<string, ulong> commandIds)
    {
        ArgumentNullException.ThrowIfNull(notes);

        var embed = string.IsNullOrWhiteSpace(notes.Text)
            ? null
            : Notes(notes, settings, commandPaths, commandIds,
                notes.Status == ReleaseAnnouncementStatus.Drafted ? DraftColor : ClosedColor);

        var components = notes.Status == ReleaseAnnouncementStatus.Drafted
            ? Buttons(notes.Id)
            : new ComponentBuilder().Build();

        return new ReleaseNotesDraftMessage(StatusLine(notes, settings), embed, components);
    }

    public static string DiscardQuestion(ReleaseNotesDraftInfo draft) =>
        $"Discard the release notes for **{draft.FromVersion} → {draft.ToVersion}**? Members won't get them. " +
        "This can't be undone; `/release-notes-admin draft` can only write new ones.";

    public static string RegenerateQuestion(ReleaseNotesDraftInfo draft) =>
        $"Have the AI write the release notes for **{draft.FromVersion} → {draft.ToVersion}** again? " +
        "It replaces the text an admin edited. This can't be undone.";

    public static string Title(string template, string version) =>
        template.Replace(ReleaseNotesConfiguration.VersionPlaceholder, version, StringComparison.Ordinal);

    public static string CompareUrl(string repository, string fromVersion, string toVersion) =>
        $"https://github.com/{repository}/compare/{Uri.EscapeDataString(fromVersion)}...{Uri.EscapeDataString(toVersion)}";

    /// <summary>
    /// Makes every command the text names clickable: <c>/random country</c> becomes a command mention when it is a
    /// real command; a group name alone (<c>/random</c>) is shown as code, since only full commands can be
    /// mentioned. Anything else that looks like one, a path in a link included, is left as it is.
    /// </summary>
    public static string LinkCommands(string text, IReadOnlyCollection<string> commandPaths, IReadOnlyDictionary<string, ulong> commandIds)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (commandPaths.Count == 0)
        {
            return text;
        }

        var paths = commandPaths as IReadOnlySet<string> ?? commandPaths.ToHashSet(StringComparer.Ordinal);
        var groups = paths.Select(path => path.Split(' ')[0]).ToHashSet(StringComparer.Ordinal);

        return CommandLike().Replace(text, match =>
        {
            // Code holding more than a command (`/random country Germany`) is an example to type: left as written.
            var inCode = match.Groups["tick"].Length > 0;
            var words = match.Groups["path"].Value.Split(' ');
            for (var length = words.Length; length >= (inCode ? words.Length : 1); length--)
            {
                var path = string.Join(' ', words[..length]);
                var rest = length < words.Length ? " " + string.Join(' ', words[length..]) : string.Empty;

                if (paths.Contains(path))
                {
                    return (commandIds.TryGetValue(words[0], out var id)
                        ? string.Create(CultureInfo.InvariantCulture, $"</{path}:{id}>")
                        : $"`/{path}`") + rest;
                }

                if (length == 1 && groups.Contains(path))
                {
                    return $"`/{path}`" + rest;
                }
            }

            return match.Value;
        });
    }

    private static Embed Notes(
        ReleaseAnnouncement notes,
        ReleaseNotesConfiguration settings,
        IReadOnlyCollection<string> commandPaths,
        IReadOnlyDictionary<string, ulong> commandIds,
        Color color)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(settings);

        var footer = $"\n\n-# [Technical details on GitHub]({CompareUrl(settings.GitHubRepository, notes.FromVersion, notes.ToVersion)})";
        var text = LinkCommands(notes.Text ?? string.Empty, commandPaths, commandIds);
        if (text.Length + footer.Length > MaxDescriptionLength)
        {
            // Mentions are longer than the commands they replace, so a text at the limit can grow past it.
            text = text[..(MaxDescriptionLength - footer.Length - 1)] + "…";
        }

        return new EmbedBuilder()
            .WithTitle(Title(settings.Title, notes.ToVersion))
            .WithDescription(text + footer)
            .WithColor(color)
            .Build();
    }

    private static string StatusLine(ReleaseAnnouncement notes, ReleaseNotesConfiguration settings)
    {
        var range = $"**{notes.FromVersion} → {notes.ToVersion}**";
        switch (notes.Status)
        {
            case ReleaseAnnouncementStatus.Published:
                var link = notes.PublishedChannelId is { } channel
                    ? string.Create(CultureInfo.InvariantCulture, $" in <#{channel}>")
                    : string.Empty;
                return $"✅ Release notes {range} published{link} by {User(notes.DecidedByDiscordUserId)} {Time(notes.DecidedAt)}.";
            case ReleaseAnnouncementStatus.Discarded:
                return $"🗑️ Release notes {range} discarded by {User(notes.DecidedByDiscordUserId)} {Time(notes.DecidedAt)}. " +
                       "The next notes start after this version.";
            case ReleaseAnnouncementStatus.Replaced:
                return $"↪️ Release notes {range} replaced by the notes for **{notes.ReplacedByVersion}**, which cover these changes too.";
        }

        var text = new StringBuilder()
            .Append("📝 **Release notes draft** ").Append(range).Append(" — ")
            .Append(notes.WrittenBy switch
            {
                ReleaseNotesAuthor.Ai => notes.Model is null ? "written by the AI." : $"written by the AI (`{notes.Model}`).",
                ReleaseNotesAuthor.Admin => $"edited by {User(notes.LastEditedByDiscordUserId)}.",
                _ => notes.LastError is null
                    ? "listed from the changes' titles."
                    : $"listed from the changes' titles, because {notes.LastError}. Edit or regenerate it before publishing."
            });

        text.Append(settings.ChannelId is { } members
            ? string.Create(CultureInfo.InvariantCulture, $"\nMembers see nothing until it is published in <#{members}>.")
            : "\nMembers see nothing until it is published.");

        if (notes.RequestedByAdmin)
        {
            text.Append("\n-# Drafted on request.");
        }

        return text.ToString();
    }

    private static MessageComponent Buttons(int id) =>
        new ComponentBuilder()
            .WithButton("Publish", Id(ComponentIds.ReleaseNotesPublishButtonId, id), ButtonStyle.Success, new Emoji("📣"))
            .WithButton("Edit", Id(ComponentIds.ReleaseNotesEditButtonId, id), ButtonStyle.Primary, new Emoji("✏️"))
            .WithButton("Regenerate", Id(ComponentIds.ReleaseNotesRegenerateButtonId, id), ButtonStyle.Secondary, new Emoji("🔄"))
            .WithButton("Discard", Id(ComponentIds.ReleaseNotesDiscardButtonId, id), ButtonStyle.Danger, new Emoji("🗑️"))
            .Build();

    private static string Id(string prefix, int id) => string.Create(CultureInfo.InvariantCulture, $"{prefix}:{id}");

    private static string User(ulong? id) => id is { } user ? string.Create(CultureInfo.InvariantCulture, $"<@{user}>") : "an admin";

    private static string Time(DateTimeOffset? at) =>
        at is { } time ? string.Create(CultureInfo.InvariantCulture, $"<t:{time.ToUnixTimeSeconds()}:R>") : string.Empty;

    /// <summary>
    /// Something written like a command: a slash, then up to three lowercase words, optionally in backticks.
    /// Never inside a word or a link (<c>github.com/efibs</c>), an existing mention (<c>&lt;/help:1&gt;</c>), nor
    /// longer code (<c>`/random country Germany`</c>), where a mention would show as its raw text.
    /// </summary>
    [GeneratedRegex(@"(?<![\w/<:.`])(?<tick>`?)/(?<path>[a-z0-9_-]+(?: [a-z0-9_-]+){0,2})\k<tick>(?![\w/])")]
    private static partial Regex CommandLike();
}
