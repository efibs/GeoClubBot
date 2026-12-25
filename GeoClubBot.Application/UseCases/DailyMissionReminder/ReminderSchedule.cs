using DomainDailyMissionReminder = Entities.DailyMissionReminder;

namespace UseCases.UseCases.DailyMissionReminder;

/// <summary>The one time a reminder fires for a day of the member's own calendar.</summary>
public readonly record struct ReminderOccurrence(DateOnly LocalDate, DateTimeOffset At);

/// <summary>
/// Works out when a reminder, stored as a local time and a time zone, fires. Every local day has exactly
/// one occurrence, also when the clocks change: a local time that is skipped that day fires as much later
/// as the clocks moved (02:30 becomes 03:30), one that exists twice fires the first time only.
/// </summary>
public static class ReminderSchedule
{
    /// <summary>The occurrence due in the minute <paramref name="nowMinute"/>, unless that day's was sent already.</summary>
    public static ReminderOccurrence? FindDue(DomainDailyMissionReminder reminder, DateTimeOffset nowMinute)
    {
        var latest = LatestOccurrence(reminder.LocalTime, reminder.TimeZoneId, nowMinute);

        return latest.At == nowMinute && IsUnsent(reminder, latest) ? latest : null;
    }

    /// <summary>
    /// The occurrence that should have fired earlier in the current UTC day but was not sent. Whatever was
    /// missed before that is moot: GeoGuessr's days are UTC days, so the day it reminded of is over.
    /// </summary>
    public static ReminderOccurrence? FindMissed(DomainDailyMissionReminder reminder, DateTimeOffset nowMinute)
    {
        var latest = LatestOccurrence(reminder.LocalTime, reminder.TimeZoneId, nowMinute);

        return latest.At.UtcDateTime.Date == nowMinute.UtcDateTime.Date && IsUnsent(reminder, latest) ? latest : null;
    }

    /// <summary>The UTC time a local time falls on today, in the time zone's own today.</summary>
    public static TimeOnly UtcTimeToday(TimeOnly localTime, string? timeZoneId, DateTimeOffset now)
    {
        var zone = ZoneOf(timeZoneId);

        return TimeOnly.FromDateTime(OccurrenceOn(LocalDateOf(now, zone), localTime, zone).At.UtcDateTime);
    }

    /// <summary>
    /// Whether two reminder times are the same to the member: the same local time in one time zone, or, in
    /// different ones, the same moment today.
    /// </summary>
    public static bool IsSameTime(
        TimeOnly localTime, string? timeZoneId, TimeOnly otherLocalTime, string? otherTimeZoneId, DateTimeOffset now) =>
        ZoneOf(timeZoneId).Id == ZoneOf(otherTimeZoneId).Id
            ? localTime == otherLocalTime
            : UtcTimeToday(localTime, timeZoneId, now) == UtcTimeToday(otherLocalTime, otherTimeZoneId, now);

    /// <summary>The last occurrence at or before <paramref name="now"/>, whether or not it was sent.</summary>
    public static ReminderOccurrence LatestOccurrence(TimeOnly localTime, string? timeZoneId, DateTimeOffset now)
    {
        var zone = ZoneOf(timeZoneId);

        // Today's occurrence may still be ahead, and yesterday's too when the clocks skipped over midnight.
        for (var date = LocalDateOf(now, zone); ; date = date.AddDays(-1))
        {
            var occurrence = OccurrenceOn(date, localTime, zone);
            if (occurrence.At <= now)
            {
                return occurrence;
            }
        }
    }

    /// <summary>When a reminder fires next: its first occurrence after <paramref name="now"/> that was not sent already.</summary>
    public static ReminderOccurrence NextOccurrence(DomainDailyMissionReminder reminder, DateTimeOffset now)
    {
        var zone = ZoneOf(reminder.TimeZoneId);

        // Yesterday's may still be ahead when the clocks skipped over midnight.
        for (var date = LocalDateOf(now, zone).AddDays(-1); ; date = date.AddDays(1))
        {
            var occurrence = OccurrenceOn(date, reminder.LocalTime, zone);
            if (occurrence.At > now && IsUnsent(reminder, occurrence))
            {
                return occurrence;
            }
        }
    }

    /// <summary>
    /// The day the reminder was last sent for, as a day in another time zone, so that moving a reminder to
    /// that zone neither sends today's again nor skips a day.
    /// </summary>
    public static DateOnly? LastSentDateIn(DomainDailyMissionReminder reminder, string? newTimeZoneId)
    {
        var oldZone = ZoneOf(reminder.TimeZoneId);
        var newZone = ZoneOf(newTimeZoneId);

        return reminder.LastSentLocalDate is { } lastSent && oldZone.Id != newZone.Id
            ? LocalDateOf(OccurrenceOn(lastSent, reminder.LocalTime, oldZone).At, newZone)
            : reminder.LastSentLocalDate;
    }

    private static ReminderOccurrence OccurrenceOn(DateOnly localDate, TimeOnly localTime, TimeZoneInfo zone)
    {
        var asIfUtc = new DateTimeOffset(localDate.ToDateTime(localTime), TimeSpan.Zero);

        // The offsets a day earlier and a day later: they differ only around a clock change. A time that
        // exists is read with whichever is in force then, the earlier one first, which picks the first of
        // a time that exists twice. A time that does not exist keeps the offset from before the change.
        var offsetBefore = zone.GetUtcOffset(asIfUtc.AddDays(-1));
        var offsetAfter = zone.GetUtcOffset(asIfUtc.AddDays(1));

        var at = asIfUtc - offsetBefore;
        var atWithNewOffset = asIfUtc - offsetAfter;
        if (zone.GetUtcOffset(at) != offsetBefore && zone.GetUtcOffset(atWithNewOffset) == offsetAfter)
        {
            at = atWithNewOffset;
        }

        return new ReminderOccurrence(localDate, at);
    }

    private static bool IsUnsent(DomainDailyMissionReminder reminder, ReminderOccurrence occurrence) =>
        reminder.LastSentLocalDate is not { } lastSent || lastSent < occurrence.LocalDate;

    private static DateOnly LocalDateOf(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    // Zones are checked when a reminder is added; one the host no longer knows is read as UTC, so that a
    // single reminder can never stop everyone else's.
    private static TimeZoneInfo ZoneOf(string? timeZoneId) =>
        !string.IsNullOrWhiteSpace(timeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone)
            ? zone
            : TimeZoneInfo.Utc;
}
