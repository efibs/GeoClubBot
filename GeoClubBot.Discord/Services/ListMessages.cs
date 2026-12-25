using System.Text;
using Discord;

namespace GeoClubBot.Discord.Services;

/// <param name="Heading">The line above the entries.</param>
/// <param name="Entries">What must stay in one piece: each is moved to the next message rather than cut.</param>
public sealed record ListSection(string Heading, IReadOnlyList<string> Entries);

/// <summary>Posts lists of any length as as many private messages as Discord's length limit asks for.</summary>
public static class ListMessages
{
    /// <summary>
    /// The messages holding the sections in order. A message ends between two entries, and a heading is never
    /// left without its first entry; only an entry too long for a message of its own is cut.
    /// Sections without entries are left out.
    /// </summary>
    public static IReadOnlyList<string> Split(IEnumerable<ListSection> sections, int limit = DiscordConfig.MaxMessageSize)
    {
        // A cut never parts a surrogate pair, so a piece needs room for two characters.
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 2);

        var messages = new List<string>();
        var current = new StringBuilder();

        foreach (var section in sections.Where(s => s.Entries.Count > 0))
        {
            var separator = "\n\n";
            var first = $"{section.Heading}\n{section.Entries[0]}";
            IEnumerable<string> blocks = first.Length <= limit
                ? [first, .. section.Entries.Skip(1)]
                : [section.Heading, .. section.Entries];

            foreach (var block in blocks)
            {
                foreach (var piece in Cut(block, limit))
                {
                    if (current.Length > 0 && current.Length + separator.Length + piece.Length > limit)
                    {
                        messages.Add(current.ToString());
                        current.Clear();
                    }

                    if (current.Length > 0)
                    {
                        current.Append(separator);
                    }

                    current.Append(piece);
                    separator = "\n";
                }
            }
        }

        if (current.Length > 0)
        {
            messages.Add(current.ToString());
        }

        return messages;
    }

    /// <summary>
    /// Sends the sections so that only the member who asked sees them, every part included. Works as the first
    /// answer to the interaction as well as after a defer.
    /// </summary>
    public static async Task SendPrivateListAsync(this IDiscordInteraction interaction, params IEnumerable<ListSection> sections)
    {
        foreach (var message in Split(sections))
        {
            if (interaction.HasResponded)
            {
                await interaction.FollowupAsync(message, ephemeral: true).ConfigureAwait(false);
            }
            else
            {
                await interaction.RespondAsync(message, ephemeral: true).ConfigureAwait(false);
            }
        }
    }

    private static IEnumerable<string> Cut(string text, int limit)
    {
        var start = 0;
        while (text.Length - start > limit)
        {
            var length = char.IsHighSurrogate(text[start + limit - 1]) ? limit - 1 : limit;
            yield return text.Substring(start, length);
            start += length;
        }

        yield return text[start..];
    }
}
