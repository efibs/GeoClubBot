using FluentAssertions;
using UseCases.UseCases.DailyMissionReminder;
using Xunit;
using DailyMissionReminderEntity = Entities.DailyMissionReminder;

namespace GeoClubBot.Tests.Application.UseCases.DailyMissionReminderTests;

/// <summary>
/// When a reminder fires. In Berlin the clocks go from 02:00 to 03:00 on 2026-03-29 (01:00 UTC) and from
/// 03:00 back to 02:00 on 2026-10-25 (01:00 UTC).
/// </summary>
public sealed class ReminderScheduleTests
{
    private const string Berlin = "Europe/Berlin";

    [Theory]
    // An ordinary time keeps its place on the member's clock.
    [InlineData("09:00", Berlin, "2026-03-28 08:00", "2026-03-29 07:00", "2026-03-30 07:00")]
    [InlineData("09:00", Berlin, "2026-10-24 07:00", "2026-10-25 08:00", "2026-10-26 08:00")]
    // The southern hemisphere changes the other way round.
    [InlineData("09:00", "Australia/Sydney", "2026-10-02 23:00", "2026-10-03 22:00", "2026-10-04 22:00")]
    // Dublin's zone data calls winter the exception, not summer.
    [InlineData("09:00", "Europe/Dublin", "2026-03-28 09:00", "2026-03-29 08:00", "2026-03-30 08:00")]
    // 02:30 is skipped on 29 March: an hour later that day, as the clocks moved.
    [InlineData("02:30", Berlin, "2026-03-28 01:30", "2026-03-29 01:30", "2026-03-30 00:30")]
    [InlineData("01:30", "Europe/Dublin", "2026-03-28 01:30", "2026-03-29 01:30", "2026-03-30 00:30")]
    // 02:30 comes twice on 25 October: the first time only.
    [InlineData("02:30", Berlin, "2026-10-24 00:30", "2026-10-25 00:30", "2026-10-26 01:30")]
    [InlineData("01:30", "Europe/Dublin", "2026-10-24 00:30", "2026-10-25 00:30", "2026-10-26 01:30")]
    // Right at the edges of both changes.
    [InlineData("01:59", Berlin, "2026-03-28 00:59", "2026-03-29 00:59", "2026-03-29 23:59")]
    [InlineData("03:00", Berlin, "2026-03-28 02:00", "2026-03-29 01:00", "2026-03-30 01:00")]
    [InlineData("03:00", Berlin, "2026-10-24 01:00", "2026-10-25 02:00", "2026-10-26 02:00")]
    // Two of these fall on one UTC day (29 March), but on different days for the member.
    [InlineData("01:30", Berlin, "2026-03-28 00:30", "2026-03-29 00:30", "2026-03-29 23:30")]
    // Beirut skips 00:00 to 01:00, so midnight itself does not exist.
    [InlineData("00:15", "Asia/Beirut", "2026-03-27 22:15", "2026-03-28 22:15", "2026-03-29 21:15")]
    // A change by New York's rules (8 March), for a time late in the evening.
    [InlineData("23:30", "America/New_York", "2026-03-08 04:30", "2026-03-09 03:30", "2026-03-10 03:30")]
    [InlineData("09:00", null, "2026-03-28 09:00", "2026-03-29 09:00", "2026-03-30 09:00")]
    public void Fires_once_per_local_day_across_a_clock_change(string localTime, string? zone, params string[] expectedUtc)
    {
        var expected = expectedUtc.Select(Utc).ToList();
        var reminder = Reminder(localTime, zone);

        FireEveryMinute(reminder, expected[0], expected[^1].AddHours(2)).Should().Equal(expected);
    }

    [Theory]
    [InlineData("02:30", "2026-10-25 01:30")] // the second 02:30
    [InlineData("02:30", "2026-10-25 23:59")]
    public void A_time_that_exists_twice_is_not_due_the_second_time(string localTime, string nowUtc) =>
        ReminderSchedule.FindDue(Reminder(localTime, Berlin), Utc(nowUtc)).Should().BeNull();

    [Fact]
    public void An_unknown_time_zone_is_read_as_utc() =>
        ReminderSchedule.FindDue(Reminder("09:00", "Not/AZone"), Utc("2026-07-01 09:00")).Should().NotBeNull();

    [Theory]
    // Time passed while the bot was down, also for the time that was skipped, or came twice.
    [InlineData("20:00", null, "2026-03-28 20:05", "2026-03-28")]
    [InlineData("20:05", null, "2026-03-28 20:05", "2026-03-28")]
    [InlineData("02:30", Berlin, "2026-03-29 01:35", "2026-03-29")]
    [InlineData("02:30", Berlin, "2026-10-25 01:45", "2026-10-25")]
    [InlineData("09:00", Berlin, "2026-03-29 07:01", "2026-03-29")]
    // Already tomorrow for the member, but still the same day for GeoGuessr.
    [InlineData("22:00", "America/New_York", "2026-07-02 05:00", "2026-07-01")]
    // Still ahead.
    [InlineData("20:06", null, "2026-03-28 20:05", null)]
    [InlineData("02:30", Berlin, "2026-03-29 01:29", null)]
    [InlineData("09:00", Berlin, "2026-10-25 07:59", null)]
    // Missed before midnight UTC: that day is over.
    [InlineData("23:50", null, "2026-03-29 00:05", null)]
    [InlineData("01:50", Berlin, "2026-07-02 00:05", null)]
    public void The_catch_up_finds_what_was_missed_today(string localTime, string? zone, string nowUtc, string? expectedDate)
    {
        var missed = ReminderSchedule.FindMissed(Reminder(localTime, zone), Utc(nowUtc));

        missed?.LocalDate.ToString("yyyy-MM-dd").Should().Be(expectedDate);
        (missed is null).Should().Be(expectedDate is null);
    }

    [Theory]
    [InlineData("02:30", "2026-03-29", "2026-03-29 12:00")]
    [InlineData("02:30", "2026-10-25", "2026-10-25 01:45")]
    public void The_catch_up_leaves_out_what_was_sent_on_that_local_day(string localTime, string sentOn, string nowUtc)
    {
        var reminder = Reminder(localTime, Berlin);
        reminder.MarkSent(DateOnly.Parse(sentOn));

        ReminderSchedule.FindMissed(reminder, Utc(nowUtc)).Should().BeNull();
    }

    [Fact]
    public void The_catch_up_still_sends_a_second_local_day_within_one_utc_day()
    {
        // 01:30 in Berlin falls at 00:30 and at 23:30 UTC on 29 March; the first was sent.
        var reminder = Reminder("01:30", Berlin);
        reminder.MarkSent(new DateOnly(2026, 3, 29));

        ReminderSchedule.FindMissed(reminder, Utc("2026-03-29 23:40"))!.Value.LocalDate.Should().Be(new DateOnly(2026, 3, 30));
    }

    [Theory]
    [InlineData("2026-01-15 12:00", "08:00")]
    [InlineData("2026-07-15 12:00", "07:00")]
    public void The_utc_time_shown_is_todays(string nowUtc, string expected) =>
        ReminderSchedule.UtcTimeToday(new TimeOnly(9, 0), Berlin, Utc(nowUtc)).Should().Be(TimeOnly.Parse(expected));

    [Fact]
    public void Two_times_in_one_zone_stay_apart_on_the_day_the_clocks_make_them_coincide()
    {
        // On 29 March 02:30 fires at 03:30.
        ReminderSchedule.IsSameTime(new TimeOnly(2, 30), Berlin, new TimeOnly(3, 30), Berlin, Utc("2026-03-29 12:00"))
            .Should().BeFalse();
    }

    private static List<DateTimeOffset> FireEveryMinute(DailyMissionReminderEntity reminder, DateTimeOffset from, DateTimeOffset to)
    {
        var fired = new List<DateTimeOffset>();
        for (var now = from; now <= to; now = now.AddMinutes(1))
        {
            if (ReminderSchedule.FindDue(reminder, now) is { } occurrence)
            {
                reminder.MarkSent(occurrence.LocalDate);
                fired.Add(now);
            }
        }

        return fired;
    }

    private static DailyMissionReminderEntity Reminder(string localTime, string? zone) =>
        DailyMissionReminderEntity.Create(123UL, TimeOnly.Parse(localTime), zone, null);

    private static DateTimeOffset Utc(string time) => new(DateTime.Parse(time), TimeSpan.Zero);

    [Theory]
    // Sent at 09:00 in Auckland on 2 July, which is still 1 July, 17:00, in New York.
    [InlineData("Pacific/Auckland", "America/New_York", 1)]
    // Sent at 09:00 in New York on 2 July, which is already 3 July, 01:00, in Auckland.
    [InlineData("America/New_York", "Pacific/Auckland", 3)]
    [InlineData("Europe/Berlin", "Europe/Berlin", 2)]
    public void LastSentDateIn_GivesTheDayItWasSentInTheNewTimeZone(string from, string to, int expectedDay)
    {
        var reminder = Entities.DailyMissionReminder.Create(1UL, new TimeOnly(9, 0), from, null);
        ReminderSchedule.LastSentDateIn(reminder, to).Should().BeNull();

        reminder.MarkSent(new DateOnly(2026, 7, 2));

        ReminderSchedule.LastSentDateIn(reminder, to).Should().Be(new DateOnly(2026, 7, expectedDay));
    }
}
