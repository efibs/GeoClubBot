using System.Text;
using Discord;
using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.DailyMissionReminder;
using Utilities;

namespace GeoClubBot.Discord.InputAdapters.Interactions.DailyMissionReminder;

[CommandContextType(InteractionContextType.Guild)]
[HelpFeature("reminders", Emoji = "⏰", Title = "Daily reminder", Order = 20,
    Summary = "A DM at times you choose, naming what you still owe today: your streak, a club mission.")]
[HelpSection(1, "What it reminds you of", """
    - **Your streak:** play the daily challenge or a duel (UTC day).
    - **A club mission:** claim one while the board has a free one and you haven't used your daily claim. If you still hold one from an earlier day, it reminds you to finish it (or ask for help) instead.
    The DM names only what is left, and none is sent once nothing is. The daily claim resets at 12:00 UK time; the reminder says when. Without a linked account I can't see your activity, so you are reminded of both.
    You can have several reminders, each with its own time and message. If I was offline at a reminder's time, I send one catch-up DM when I'm back.
    """)]
[Group("daily-reminder", "Your daily DMs to keep your streak and claim a club mission")]
public class DailyMissionReminderModule(
    ISender mediator,
    ILogger<DailyMissionReminderModule> logger,
    IConfirmationPrompts confirmations) : ClubBotInteractionModule(mediator, logger)
{
    [SlashCommand("add", "Add a daily reminder, or change the one at that time")]
    [HelpDetail("""
        Write `{{outstanding_text}}` in your message where what you still owe should go. It starts with a verb and ends the sentence, so `Time for GeoGuessr! Don't forget to {{outstanding_text}}` becomes
        > Time for GeoGuessr! Don't forget to play the daily challenge (or a duel) and claim a club mission (5 still free on board 3, the daily claim resets in 4 hours)!
        Without it, what you still owe is added below your text.
        """)]
    public Task AddReminderAsync(
        [Summary(description: "When, e.g. 9:00, 21:30 or 9pm")] string time,
        [Autocomplete(typeof(TimezoneAutocompleteHandler))][Summary(description: "Your time zone, e.g. Europe/Berlin; needed once, then your last reminder's is used")] string? timezone = null,
        [Summary(description: "Your own text; {{outstanding_text}} marks where what you still owe goes")] string? message = null) =>
        ExecuteAsync(
            async ct =>
            {
                var localTime = ReminderTimeParser.Parse(time);
                if (localTime.IsFailure)
                {
                    await FollowupFailureAsync(localTime.Error).ConfigureAwait(false);
                    return;
                }

                var result = await Mediator
                    .Send(new AddDailyMissionReminderCommand(Context.User.Id, localTime.Value, timezone, message), ct)
                    .ConfigureAwait(false);

                if (result.IsFailure)
                {
                    await FollowupErrorAsync(
                            result.Error.Code == DailyMissionReminderHandlers.TimeZoneNeededCode
                                ? $"{result.Error.Message}\nRun the command again with the `timezone` option filled in: it "
                                  + "suggests time zones as you type. Your next reminders will use the same one."
                                : FriendlyMessageFor(result.Error))
                        .ConfigureAwait(false);
                    return;
                }

                var verb = result.Value.Outcome == AddReminderOutcome.Updated ? "updated" : "set";
                var baseMessage = $"Daily reminder {verb} for **{localTime.Value:HH\\:mm}** ({result.Value.TimeZoneId}). "
                    + "You will receive a DM each day at that time.";

                var dmResult = result.Value.DmDelivery;
                string followup;
                if (dmResult.IsSuccess)
                {
                    followup = $"{baseMessage}\n\n📬 I've just sent you a test DM. If you **didn't** receive it, you must enable "
                        + "direct messages from server members/bots, otherwise you won't get your reminders.";
                }
                else if (dmResult.Error.Type == ErrorType.Forbidden)
                {
                    // Permanent: the user has DMs from the bot disabled or has blocked it.
                    followup = $"{baseMessage}\n\n⚠️ I couldn't send you a test DM because you don't accept direct messages "
                        + "from the bot, so you won't receive your reminders. Please enable direct messages from server "
                        + "members/bots (Server name → Privacy Settings → Allow direct messages), then run this command again.";
                }
                else
                {
                    // Transient: your reminder is saved, the test DM just failed this time.
                    followup = $"{baseMessage}\n\n⚠️ Your reminder is saved, but I couldn't send a test DM right now due to a "
                        + "temporary problem. If you don't receive reminders, make sure you allow direct messages from "
                        + "server members/bots and re-run this command to test again.";
                }

                await FollowupAsync(
                        followup + ReminderMessage.QuoteExample(result.Value.Example),
                        ephemeral: true,
                        allowedMentions: AllowedMentions.None)
                    .ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to add the daily reminder. Please try again later.");

    [SlashCommand("edit", "Change the time, time zone or message of one of your daily reminders")]
    [HelpDetail("Only what you fill in changes. If today's reminder was already sent, a new time starts tomorrow.")]
    public Task EditReminderAsync(
        [Autocomplete(typeof(ReminderAutocompleteHandler))][Summary(description: "The reminder to change, picked by its time")] string reminder,
        [Summary(description: "The new time, e.g. 9:00, 21:30 or 9pm")] string? time = null,
        [Autocomplete(typeof(TimezoneAutocompleteHandler))][Summary(description: "The new time zone, e.g. Europe/Berlin; the time stays the same there")] string? timezone = null,
        [Summary(description: "Your new text; {{outstanding_text}} marks where what you still owe goes")] string? message = null,
        [Summary("default-message", "Drop your own text and use the default one again")] bool defaultMessage = false) =>
        ExecuteAsync(
            async ct =>
            {
                if (!Guid.TryParse(reminder, out var reminderId))
                {
                    await FollowupErrorAsync("Please pick a reminder from the list.").ConfigureAwait(false);
                    return;
                }

                TimeOnly? localTime = null;
                if (!string.IsNullOrWhiteSpace(time))
                {
                    var parsed = ReminderTimeParser.Parse(time);
                    if (parsed.IsFailure)
                    {
                        await FollowupFailureAsync(parsed.Error).ConfigureAwait(false);
                        return;
                    }

                    localTime = parsed.Value;
                }

                var result = await Mediator
                    .Send(
                        new EditDailyMissionReminderCommand(
                            Context.User.Id, reminderId, localTime, timezone, message, defaultMessage),
                        ct)
                    .ConfigureAwait(false);

                if (result.IsFailure)
                {
                    await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                    return;
                }

                var edited = result.Value;
                await FollowupAsync(
                        $"Daily reminder updated: **{edited.LocalTime:HH\\:mm}** ({edited.TimeZoneId ?? "UTC"}), "
                        + $"next on <t:{edited.NextAt.ToUnixTimeSeconds()}:f>."
                        + ReminderMessage.QuoteExample(edited.Example),
                        ephemeral: true,
                        allowedMentions: AllowedMentions.None)
                    .ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to change the daily reminder. Please try again later.");

    [SlashCommand("remove", "Remove one of your daily reminders")]
    [HelpDetail(HelpDetailAttribute.AsksFirst)]
    public Task RemoveReminderAsync(
        [Autocomplete(typeof(ReminderAutocompleteHandler))][Summary(description: "The reminder to remove, picked by its time")] string reminder) =>
        ExecuteAsync(
            async ct =>
            {
                if (!Guid.TryParse(reminder, out var reminderId))
                {
                    await FollowupAsync("Please pick a reminder from the list.", ephemeral: true).ConfigureAwait(false);
                    return;
                }

                var discordUserId = Context.User.Id;
                var reminders = await Mediator.Send(new ListDailyMissionRemindersQuery(discordUserId), ct).ConfigureAwait(false);
                if (reminders.FirstOrDefault(r => r.Id == reminderId) is not { } picked)
                {
                    await FollowupErrorAsync(ReminderRemovalReplies.NotFound).ConfigureAwait(false);
                    return;
                }

                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    ReminderRemovalReplies.RemoveQuestion(picked),
                    async (sender, token) =>
                    {
                        var result = await sender
                            .Send(new RemoveDailyMissionReminderCommand(discordUserId, reminderId), token)
                            .ConfigureAwait(false);
                        return ConfirmationOutcome.Private(result.IsSuccess
                            ? "That daily reminder has been removed."
                            : ReminderRemovalReplies.NotFound);
                    },
                    RemoveFailed,
                    IsOwnMatter: true)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: RemoveFailed);

    private const string RemoveFailed = "Failed to remove the daily reminder. Please try again later.";

    [SlashCommand("clear", "Remove all of your daily reminders")]
    [HelpDetail(HelpDetailAttribute.AsksFirst)]
    public Task ClearRemindersAsync() =>
        ExecuteAsync(
            async ct =>
            {
                var discordUserId = Context.User.Id;
                var reminders = await Mediator.Send(new ListDailyMissionRemindersQuery(discordUserId), ct).ConfigureAwait(false);
                if (reminders.Count == 0)
                {
                    await FollowupErrorAsync(ReminderRemovalReplies.NoReminders).ConfigureAwait(false);
                    return;
                }

                await confirmations.AskAsync(Context.Interaction, new ConfirmationQuestion(
                    ReminderRemovalReplies.ClearQuestion(reminders),
                    async (sender, token) =>
                    {
                        var result = await sender
                            .Send(new ClearDailyMissionRemindersCommand(discordUserId), token)
                            .ConfigureAwait(false);
                        return ConfirmationOutcome.Private(result.IsSuccess
                            ? "All of your daily reminders have been removed."
                            : ReminderRemovalReplies.NoReminders);
                    },
                    ClearFailed,
                    IsOwnMatter: true)).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: ClearFailed);

    private const string ClearFailed = "Failed to clear the daily reminders. Please try again later.";

    [SlashCommand("list", "List your daily reminders: times, time zones, messages and when each was last sent")]
    public Task ListAsync() =>
        ExecuteAsync(
            async ct =>
            {
                var reminders = await Mediator
                    .Send(new ListDailyMissionRemindersQuery(Context.User.Id), ct)
                    .ConfigureAwait(false);

                if (reminders.Count == 0)
                {
                    await FollowupAsync("You don't have any daily reminders.", ephemeral: true)
                        .ConfigureAwait(false);
                    return;
                }

                var builder = new StringBuilder();
                builder.AppendLine($"**Your Daily Reminders** ({reminders.Count})");

                foreach (var reminder in reminders)
                {
                    var tzDisplay = reminder.TimeZoneId ?? "UTC";
                    var messageDisplay = string.IsNullOrWhiteSpace(reminder.CustomMessage) ? "Default" : reminder.CustomMessage;
                    var lastSentDisplay = reminder.LastSentLocalDate?.ToString("yyyy-MM-dd") ?? "Never";

                    builder.AppendLine();
                    builder.AppendLine($"• **{reminder.LocalTime:HH\\:mm}** ({tzDisplay})");
                    builder.AppendLine($"  Message: {messageDisplay}");
                    builder.AppendLine($"  Last sent: {lastSentDisplay}");
                }

                await FollowupAsync(builder.ToString(), ephemeral: true).ConfigureAwait(false);
            },
            ephemeral: true,
            failureMessage: "Failed to list your daily reminders. Please try again later.");
}
