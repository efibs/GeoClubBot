namespace Entities;

public class DailyMissionReminder : BaseEntity
{
    // A user can have several reminders, so the identity is a surrogate key rather than the
    // Discord user id (which is now just an indexed foreign-key-style column). New ones are version 7
    // GUIDs, which sort by when they were made: that tells which reminder was added last.
    public Guid Id { get; private set; }

    public ulong DiscordUserId { get; private set; }

    /// <summary>
    /// The member's wall-clock time in <see cref="TimeZoneId"/>. Never stored as UTC: the UTC time of
    /// the same wall-clock time changes with the clocks, so it is worked out for each day.
    /// </summary>
    public TimeOnly LocalTime { get; private set; }

    /// <summary>The time zone <see cref="LocalTime"/> is in; null means UTC (the member gave none).</summary>
    public string? TimeZoneId { get; private set; }

    public string? CustomMessage { get; private set; }

    /// <summary>The day, in the member's time zone, whose reminder was sent last.</summary>
    public DateOnly? LastSentLocalDate { get; private set; }

    public static DailyMissionReminder Create(
        ulong discordUserId,
        TimeOnly localTime,
        string? timeZoneId,
        string? customMessage)
    {
        return new DailyMissionReminder
        {
            Id = Guid.CreateVersion7(),
            DiscordUserId = discordUserId,
            LocalTime = localTime,
            TimeZoneId = timeZoneId,
            CustomMessage = customMessage
        };
    }

    public void UpdateSchedule(TimeOnly localTime, string? timeZoneId, string? customMessage)
    {
        LocalTime = localTime;
        TimeZoneId = timeZoneId;
        CustomMessage = customMessage;
        LastSentLocalDate = null;
    }

    public void MarkSent(DateOnly localDate) => LastSentLocalDate = localDate;

    private DailyMissionReminder()
    {
    }
}
