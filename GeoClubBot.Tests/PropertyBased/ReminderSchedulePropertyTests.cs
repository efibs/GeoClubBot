using CsCheck;
using FluentAssertions;
using UseCases.UseCases.DailyMissionReminder;
using Xunit;

namespace GeoClubBot.Tests.PropertyBased;

/// <summary>
/// Whatever the time, the zone and the day: walking back from any moment meets every local day once, each
/// earlier than the next, and a day's occurrence shows the wanted time unless the clocks skipped it.
/// </summary>
public sealed class ReminderSchedulePropertyTests
{
    private static readonly string?[] Zones =
    [
        null, "Europe/Berlin", "Europe/Dublin", "Africa/Casablanca", "America/New_York", "America/Santiago",
        "America/Havana", "America/Nuuk", "Asia/Beirut", "Asia/Kolkata", "Australia/Lord_Howe", "Pacific/Chatham",
        "Pacific/Kiritimati"
    ];

    private static readonly DateTimeOffset Start = new(2023, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Every_local_day_has_exactly_one_occurrence() =>
        Gen.Select(Gen.Int[0, 24 * 60 - 1], Gen.Int[0, Zones.Length - 1], Gen.Int[0, 5 * 365 * 24 * 60])
            .Sample((minuteOfDay, zoneIndex, minutes) =>
            {
                var localTime = TimeOnly.MinValue.AddMinutes(minuteOfDay);
                var zoneId = Zones[zoneIndex];
                var zone = zoneId is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(zoneId);
                var now = Start.AddMinutes(minutes);

                var latest = ReminderSchedule.LatestOccurrence(localTime, zoneId, now);
                var before = ReminderSchedule.LatestOccurrence(localTime, zoneId, latest.At.AddMinutes(-1));

                latest.At.Should().BeOnOrBefore(now);
                before.LocalDate.Should().Be(latest.LocalDate.AddDays(-1));
                (latest.At - before.At).Should().BeCloseTo(TimeSpan.FromDays(1), TimeSpan.FromHours(1));

                var wanted = latest.LocalDate.ToDateTime(localTime);
                var shown = TimeZoneInfo.ConvertTime(latest.At, zone).DateTime;
                if (zone.IsInvalidTime(wanted))
                {
                    shown.Should().BeAfter(wanted).And.BeOnOrBefore(wanted.AddHours(1));
                }
                else
                {
                    shown.Should().Be(wanted);
                }
            });
}
