using FluentAssertions;
using UseCases.UseCases.Excuses;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.Excuses;

public sealed class ExcuseDaysTests
{
    private static readonly DateOnly NewYearsEve = new(2026, 12, 31);

    [Fact]
    public void BothDaysCountAsWholeUtcDays()
    {
        var period = ExcuseDays.ToTimeRange(new DateOnly(2026, 12, 24), NewYearsEve).Value;

        period.From.Should().BeExactly(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
        period.To.Should().BeExactly(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
    }

    [Fact]
    public void ASingleDay_IsExcusedFromItsStartToItsEnd()
    {
        var period = ExcuseDays.ToTimeRange(NewYearsEve, NewYearsEve).Value;

        period.ToTimeSpan().Should().Be(TimeSpan.FromDays(1) - TimeSpan.FromTicks(1));
    }

    [Fact]
    public void AFirstDayAfterTheLast_IsRefused()
    {
        var error = ExcuseDays.ToTimeRange(NewYearsEve, NewYearsEve.AddDays(-1)).Error;

        error.Type.Should().Be(ErrorType.Validation);
        error.Message.Should().Be("The excuse's first day lies after its last day.");
    }

    [Fact]
    public void TheLargestDate_DoesNotOverflow() =>
        ExcuseDays.ToTimeRange(NewYearsEve, DateOnly.MaxValue).Value.To.Should().Be(DateTimeOffset.MaxValue);
}
