using Configuration;
using FluentAssertions;
using UseCases.UseCases.DailyMissionReminder;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.DailyMissionReminderTests;

public sealed class ReminderMessageTests
{
    private static readonly DailyMissionReminderConfiguration Config = new()
    {
        Schedule = "0 * * * * ?",
        DefaultMessage = "Don't forget to {{outstanding_text}}"
    };

    [Theory]
    [InlineData(null, "Don't forget to play!")]
    [InlineData("  ", "Don't forget to play!")]
    [InlineData("Go: {{outstanding_text}}", "Go: play!")]
    [InlineData("Go: {{mission_text}}", "Go: play!")]
    [InlineData("Wake up", "Wake up\nStill to do today: play!")]
    public void Render_AlwaysSaysWhatIsOwed(string? customMessage, string expected)
    {
        ReminderMessage.Render(customMessage, "play!", Config).Should().Be(expected);
    }

    [Fact]
    public void Render_StaysWithinWhatDiscordAccepts_HoweverOftenThePlaceholderIsRepeated()
    {
        var customMessage = string.Concat(Enumerable.Repeat("{{outstanding_text}}", 25));

        ReminderMessage.Render(customMessage, new string('x', 200), Config)
            .Should().HaveLength(ReminderMessage.MaxLength).And.EndWith("…");
    }

    [Fact]
    public void QuoteExample_IsEmpty_WhenThereIsNothingToRemindOf()
    {
        ReminderMessage.QuoteExample(null).Should().BeEmpty();
        ReminderMessage.QuoteExample("Go").Should().EndWith(">>> Go");
    }
}
