using System.Globalization;
using System.Text.RegularExpressions;
using Utilities;

namespace UseCases.UseCases.DailyMissionReminder;

/// <summary>
/// Reads the time a member typed for a reminder: <c>9:00</c>, <c>9</c>, <c>0900</c>, <c>21:00</c>,
/// <c>9pm</c> or <c>9:30 pm</c>. Used by the slash commands and the dashboard alike.
/// </summary>
public static partial class ReminderTimeParser
{
    public static Result<TimeOnly> Parse(string? text)
    {
        var match = TimePattern().Match(text?.Trim() ?? string.Empty);
        if (!match.Success)
        {
            return Unreadable;
        }

        var hour = Number(match.Groups["hour"]);
        var minute = match.Groups["minute"].Success ? Number(match.Groups["minute"]) : 0;

        if (match.Groups["half"].Success)
        {
            if (hour is < 1 or > 12)
            {
                return Unreadable;
            }

            // 12 am is midnight and 12 pm is noon.
            var isAfternoon = match.Groups["half"].Value is "p" or "P";
            hour = hour % 12 + (isAfternoon ? 12 : 0);
        }

        return hour > 23 || minute > 59 ? Unreadable : new TimeOnly(hour, minute);
    }

    private static Error Unreadable => Error.Validation(
        "daily_mission_reminder.invalid_time",
        "I can't read that time. Please write it like 9:00, 21:30 or 9pm.");

    private static int Number(Group digits) => int.Parse(digits.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\A(?<hour>[0-9]{1,2})(?::?(?<minute>[0-9]{2}))?(?:\s*(?<half>[ap])m)?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
}
