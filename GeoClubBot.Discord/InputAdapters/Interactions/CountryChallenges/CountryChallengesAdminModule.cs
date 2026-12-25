using Constants;
using Discord;
using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.CountryChallenges;

namespace GeoClubBot.Discord.InputAdapters.Interactions.CountryChallenges;

[CommandContextType(InteractionContextType.Guild)]
[DefaultMemberPermissions(GuildPermission.Administrator)]
[HelpFeature("country-challenges")]
[Group("country-challenges-admin", "Check and run the country challenges")]
public partial class CountryChallengesAdminModule(
    ISender mediator,
    ILogger<CountryChallengesAdminModule> logger,
    IConfirmationPrompts confirmations) : ClubBotInteractionModule(mediator, logger)
{
    [SlashCommand("preview", "Check the challenge file and show what would be posted on a day, without posting")]
    [HelpDetail("Nobody is pinged. How to set the challenges up: `Documentation/CountryChallengesGuide.md` in the bot's repository.")]
    public Task PreviewAsync(
        [Summary(description: "A date (yyyy-MM-dd) or a weekday such as 'sunday'; today if left out")]
        string? day = null) =>
        ExecuteAsync(
            async ct =>
            {
                DateOnly? date = null;
                DayOfWeek? weekday = null;
                if (day is not null && !CountryChallengesFormatter.TryParseDay(day, out date, out weekday))
                {
                    await FollowupAsync($"'{day}' is neither a date (yyyy-MM-dd) nor a weekday.", ephemeral: true)
                        .ConfigureAwait(false);
                    return;
                }

                var result = await Mediator.Send(new PreviewCountryChallengesQuery(date, weekday), ct).ConfigureAwait(false);
                if (result.IsFailure)
                {
                    await SendAsync([FriendlyMessageFor(result.Error)]).ConfigureAwait(false);
                    return;
                }

                await SendAsync(CountryChallengesFormatter.Preview(result.Value)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to preview the country challenges. Please check the logs.");

    [SlashCommand("post-now", "Run today's country challenges now; anything already posted today is skipped")]
    [HelpDetail("Due results, the leaderboard if due, and today's challenges. Safe to repeat, e.g. after I was offline at the scheduled time.")]
    public Task PostNowAsync() =>
        ExecuteAsync(
            async ct =>
            {
                var result = await Mediator.Send(new RunCountryChallengesCommand(), ct).ConfigureAwait(false);
                if (result.IsFailure)
                {
                    await SendAsync([FriendlyMessageFor(result.Error)]).ConfigureAwait(false);
                    return;
                }

                await SendAsync(CountryChallengesFormatter.RunReport(result.Value)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Running the country challenges failed. Please check the logs.");

    [SlashCommand("results-now", "Post the results of every challenge still waiting for them, even before they are due")]
    [HelpDetail("Awards the points and roles too. A challenge nobody has played closes with \"No one participated\", so wait until the players are done. " + HelpDetailAttribute.AsksFirst)]
    public Task ResultsNowAsync() =>
        ExecuteAsync(
            async ct =>
            {
                var pending = await Mediator.Send(new ReadPendingCountryChallengesQuery(), ct).ConfigureAwait(false);
                if (pending.IsFailure)
                {
                    await SendAsync([FriendlyMessageFor(pending.Error)]).ConfigureAwait(false);
                    return;
                }

                if (pending.Value.Count == 0)
                {
                    await SendAsync(CountryChallengesFormatter.EvaluationReport(CountryChallengeEvaluationOutcome.Nothing))
                        .ConfigureAwait(false);
                    return;
                }

                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    CountryChallengesFormatter.ResultsNowQuestion(pending.Value),
                    async (sender, token) =>
                    {
                        var result = await sender.Send(new EvaluateCountryChallengesNowCommand(), token).ConfigureAwait(false);
                        return result.IsSuccess
                            ? new ConfirmationOutcome(CountryChallengesFormatter.EvaluationReport(result.Value))
                            : ConfirmationOutcome.Private(FriendlyMessageFor(result.Error));
                    },
                    ResultsFailed)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: ResultsFailed);

    private const string ResultsFailed = "Evaluating the country challenges failed. Please check the logs.";

    /// <summary>
    /// Opens the import form. Not routed through <see cref="ClubBotInteractionModule.ExecuteAsync"/>, which
    /// defers first — a modal has to be the interaction's immediate response.
    /// </summary>
    [SlashCommand("import-standings", "Import the standings kept by hand before I tracked them")]
    [HelpDetail("Opens a form: one player per line, nickname (or profile link) then points, like `Fibs 12`. Nothing is imported unless every line names exactly one player; importing again replaces the previous import, after asking you to confirm.")]
    public async Task ImportStandingsAsync()
    {
        try
        {
            await Context.Interaction
                .RespondWithModalAsync<ImportStandingsModal>(ComponentIds.CountryChallengeImportStandingsModalId)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogImportModalOpenFailed(Logger, ex);
            await RespondAsync("Failed to open the import form.", ephemeral: true).ConfigureAwait(false);
        }
    }

    [ModalInteraction(ComponentIds.CountryChallengeImportStandingsModalId, true)]
    public Task ImportStandingsSubmittedAsync(ImportStandingsModal modal) =>
        ExecuteAsync(
            async ct =>
            {
                var imported = await Mediator.Send(new ReadImportedCountryChallengeStandingsQuery(), ct).ConfigureAwait(false);
                if (imported.IsFailure)
                {
                    await SendAsync([FriendlyMessageFor(imported.Error)]).ConfigureAwait(false);
                    return;
                }

                var standings = modal.Standings;
                if (imported.Value.PlayerCount == 0)
                {
                    await SendAsync((await ImportAsync(Mediator, standings, ct).ConfigureAwait(false)).Messages)
                        .ConfigureAwait(false);
                    return;
                }

                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    CountryChallengesFormatter.ReplaceImportQuestion(imported.Value),
                    (sender, token) => ImportAsync(sender, standings, token),
                    ImportFailed)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: ImportFailed);

    private const string ImportFailed = "Importing the standings failed. Nothing was imported; please check the logs.";

    private static async Task<ConfirmationOutcome> ImportAsync(ISender sender, string standings, CancellationToken ct)
    {
        var result = await sender.Send(new ImportCountryChallengeStandingsCommand(standings), ct).ConfigureAwait(false);
        return new ConfirmationOutcome(result.IsSuccess
            ? CountryChallengesFormatter.Import(result.Value)
            : CountryChallengesFormatter.Split([FriendlyMessageFor(result.Error)]));
    }

    /// <summary>
    /// Ephemeral, and pinging no one: a preview shows role mentions exactly as they will look, but must not
    /// notify anybody.
    /// </summary>
    private async Task SendAsync(IEnumerable<string> messages)
    {
        foreach (var message in CountryChallengesFormatter.Split(messages))
        {
            await FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
        }
    }

    [LoggerMessage(LogLevel.Error, "Failed to open the country challenge standings import form.")]
    static partial void LogImportModalOpenFailed(ILogger logger, Exception ex);
}
