namespace GeoClubBot.Discord.InputAdapters.Interactions.DailyMissionReminder;

/// <summary>What a member reads before and after removing their reminders (#657).</summary>
public static class ReminderRemovalReplies
{
    public const string NotFound = "That daily reminder could not be found.";

    public const string NoReminders = "You don't have any daily reminders.";

    public static string RemoveQuestion(Entities.DailyMissionReminder reminder)
    {
        ArgumentNullException.ThrowIfNull(reminder);

        var message = string.IsNullOrWhiteSpace(reminder.CustomMessage) ? string.Empty : ", with its message";
        return $"Remove your daily reminder at {Time(reminder)}{message}? This can't be undone.";
    }

    public static string ClearQuestion(IReadOnlyCollection<Entities.DailyMissionReminder> reminders)
    {
        ArgumentNullException.ThrowIfNull(reminders);

        return reminders.Count == 1
            ? RemoveQuestion(reminders.First())
            : $"Remove all {reminders.Count} of your daily reminders ({string.Join(", ", reminders.Select(Time))})? This can't be undone.";
    }

    private static string Time(Entities.DailyMissionReminder reminder) =>
        $"**{reminder.LocalTime:HH\\:mm}** ({reminder.TimeZoneId ?? "UTC"})";
}
