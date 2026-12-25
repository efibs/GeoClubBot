using Discord;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;

/// <summary>
/// What the strike and the excuse picker share: the label <c>"Nickname — dates (state)"</c>, and finding an
/// entry by what was typed before the list is cut to what Discord shows.
/// </summary>
internal static class DatedEntrySuggestions
{
    private const int MaxSuggestions = 25;
    private const int MaxLabelLength = 100;

    internal readonly record struct Entry(Guid Id, string Nickname, string Dates, string State);

    /// <summary>
    /// The first entries, in the order given, that contain every typed word ("alice 2026-06").
    /// </summary>
    internal static IEnumerable<AutocompleteResult> Build(IEnumerable<Entry> entries, string input)
    {
        var words = input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return entries
            .Select(entry => (Entry: entry, Label: BuildLabel(entry)))
            .Where(e => words.All(word =>
                e.Label.Contains(word, StringComparison.OrdinalIgnoreCase)
                // A nickname too long for the label is still found by its end.
                || e.Entry.Nickname.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .Take(MaxSuggestions)
            .Select(e => new AutocompleteResult(e.Label, e.Entry.Id.ToString()));
    }

    private static string BuildLabel(Entry entry)
    {
        var suffix = $" — {entry.Dates} ({entry.State})";
        var room = MaxLabelLength - suffix.Length;

        // Only the nickname is shortened, so that the dates and the state always show.
        if (entry.Nickname.Length <= room)
        {
            return entry.Nickname + suffix;
        }

        var end = room - 1;
        if (char.IsHighSurrogate(entry.Nickname[end - 1]))
        {
            end--;
        }

        return entry.Nickname[..end] + "…" + suffix;
    }
}
