using Configuration;
using Discord;
using Discord.Interactions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using UseCases.UseCases.Strikes;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;

/// <summary>Suggests the strikes that can be revoked: every one that is not revoked yet.</summary>
public sealed class ActiveStrikeIdAutocompleteHandler() : StrikeIdAutocompleteHandler(revoked: false);

/// <summary>Suggests the strikes whose revocation can be undone.</summary>
public sealed class RevokedStrikeIdAutocompleteHandler() : StrikeIdAutocompleteHandler(revoked: true);

/// <summary>
/// Suggests existing strikes, newest first, so admins pick one instead of pasting a raw GUID. The label is
/// <c>"Nickname — date (state)"</c>; the option value is the strike id.
/// </summary>
public abstract class StrikeIdAutocompleteHandler(bool revoked) : AutocompleteHandler
{
    internal readonly record struct StrikeOption(
        Guid StrikeId, string Nickname, DateTimeOffset Timestamp, bool Revoked, bool Expired);

    public override async Task<AutocompletionResult> GenerateSuggestionsAsync(
        IInteractionContext context,
        IAutocompleteInteraction autocompleteInteraction,
        IParameterInfo parameter,
        IServiceProvider services)
    {
        var mediator = services.GetRequiredService<ISender>();
        var decay = services.GetRequiredService<IOptions<ActivityCheckerConfiguration>>().Value.StrikeDecayTimeSpan;
        var strikes = await mediator.Send(new ReadAllStrikesQuery()).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var options = strikes.Select(s => new StrikeOption(
            s.StrikeId, s.ClubMember?.User?.Nickname ?? "Unknown", s.Timestamp, s.Revoked, s.IsExpired(now, decay)));

        var input = autocompleteInteraction.Data.Current.Value?.ToString() ?? string.Empty;

        return AutocompletionResult.FromSuccess(BuildSuggestions(options, revoked, input));
    }

    internal static IEnumerable<AutocompleteResult> BuildSuggestions(
        IEnumerable<StrikeOption> strikes, bool revoked, string input) =>
        DatedEntrySuggestions.Build(
            strikes
                .Where(s => s.Revoked == revoked)
                .OrderByDescending(s => s.Timestamp)
                .ThenBy(s => s.Nickname, StringComparer.OrdinalIgnoreCase)
                .Select(s => new DatedEntrySuggestions.Entry(
                    s.StrikeId, s.Nickname, $"{s.Timestamp:yyyy-MM-dd}", StateOf(s))),
            input);

    // An expired strike still counts as active until the next weekly check deletes it, so it is offered, but marked.
    private static string StateOf(StrikeOption strike) => (strike.Revoked, strike.Expired) switch
    {
        (true, true) => "revoked, expired",
        (true, false) => "revoked",
        (false, true) => "expired",
        (false, false) => "active"
    };
}
