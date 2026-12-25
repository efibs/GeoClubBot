using Discord;
using Discord.Interactions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using UseCases.UseCases.Excuses;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;

/// <summary>
/// Suggests existing excuses so admins pick one instead of pasting a raw GUID: current and upcoming ones
/// first, then past ones, newest first in both. The label is <c>"Nickname — from→to (state)"</c>; the option
/// value is the excuse id.
/// </summary>
public class ExcuseIdAutocompleteHandler : AutocompleteHandler
{
    internal readonly record struct ExcuseOption(Guid ExcuseId, string Nickname, DateTimeOffset From, DateTimeOffset To);

    public override async Task<AutocompletionResult> GenerateSuggestionsAsync(
        IInteractionContext context,
        IAutocompleteInteraction autocompleteInteraction,
        IParameterInfo parameter,
        IServiceProvider services)
    {
        var mediator = services.GetRequiredService<ISender>();
        var excuses = await mediator.Send(new ReadExcusesQuery()).ConfigureAwait(false);

        var options = excuses.Select(e =>
            new ExcuseOption(e.ExcuseId, e.ClubMember?.User?.Nickname ?? "Unknown", e.From, e.To));

        var input = autocompleteInteraction.Data.Current.Value?.ToString() ?? string.Empty;

        return AutocompletionResult.FromSuccess(BuildSuggestions(options, DateTimeOffset.UtcNow, input));
    }

    internal static IEnumerable<AutocompleteResult> BuildSuggestions(
        IEnumerable<ExcuseOption> excuses, DateTimeOffset now, string input) =>
        DatedEntrySuggestions.Build(
            excuses
                .OrderBy(e => e.To < now)
                .ThenByDescending(e => e.From)
                .ThenBy(e => e.Nickname, StringComparer.OrdinalIgnoreCase)
                .Select(e => new DatedEntrySuggestions.Entry(
                    e.ExcuseId, e.Nickname, $"{e.From:yyyy-MM-dd}→{e.To:yyyy-MM-dd}", StateOf(e, now))),
            input);

    private static string StateOf(ExcuseOption excuse, DateTimeOffset now) =>
        excuse.To < now ? "past" : excuse.From > now ? "upcoming" : "current";
}
