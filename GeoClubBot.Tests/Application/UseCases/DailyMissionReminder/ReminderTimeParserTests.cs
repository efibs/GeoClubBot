using FluentAssertions;
using UseCases.UseCases.DailyMissionReminder;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.DailyMissionReminderTests;

public sealed class ReminderTimeParserTests
{
    [Theory]
    [InlineData("9:00", 9, 0)]
    [InlineData("09:00", 9, 0)]
    [InlineData("9", 9, 0)]
    [InlineData("21", 21, 0)]
    [InlineData("0", 0, 0)]
    [InlineData("0900", 9, 0)]
    [InlineData("930", 9, 30)]
    [InlineData("21:00", 21, 0)]
    [InlineData("23:59", 23, 59)]
    [InlineData("9pm", 21, 0)]
    [InlineData("9 AM", 9, 0)]
    [InlineData("9:30 pm", 21, 30)]
    [InlineData("  9:30PM ", 21, 30)]
    [InlineData("12am", 0, 0)]
    [InlineData("12:15 pm", 12, 15)]
    public void Parse_ReadsTheUsualWaysToWriteATime(string text, int hour, int minute)
    {
        ReminderTimeParser.Parse(text).Value.Should().Be(new TimeOnly(hour, minute));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("25")]
    [InlineData("24:00")]
    [InlineData("13pm")]
    [InlineData("0am")]
    [InlineData("9:60")]
    [InlineData("9:5")]
    [InlineData("9:")]
    [InlineData("-9")]
    [InlineData("9:00:00")]
    [InlineData("09000")]
    [InlineData("half past six")]
    [InlineData("٩")]
    public void Parse_RefusesAnythingElse_WithAnExample(string? text)
    {
        var result = ReminderTimeParser.Parse(text);

        result.Error.Type.Should().Be(ErrorType.Validation);
        result.Error.Message.Should().Contain("9pm");
    }
}
