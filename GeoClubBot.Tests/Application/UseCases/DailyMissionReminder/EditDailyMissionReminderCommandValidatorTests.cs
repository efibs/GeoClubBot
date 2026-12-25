using FluentAssertions;
using UseCases.UseCases.DailyMissionReminder;
using UseCases.UseCases.DailyMissionReminder.Validators;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.DailyMissionReminder;

public sealed class EditDailyMissionReminderCommandValidatorTests
{
    private static readonly EditDailyMissionReminderCommand Nothing = new(123UL, Guid.NewGuid());

    private readonly EditDailyMissionReminderCommandValidator _validator = new();

    [Fact]
    public void Validate_Succeeds_WithAnySingleChange()
    {
        _validator.Validate(Nothing with { LocalTime = new TimeOnly(9, 0) }).IsValid.Should().BeTrue();
        _validator.Validate(Nothing with { TimeZoneId = "Europe/Berlin" }).IsValid.Should().BeTrue();
        _validator.Validate(Nothing with { CustomMessage = "hi" }).IsValid.Should().BeTrue();
        _validator.Validate(Nothing with { UseDefaultMessage = true }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_Fails_WithNothingToChange_OrContradictingMessages_OrAnUnknownZone()
    {
        _validator.Validate(Nothing).IsValid.Should().BeFalse();
        _validator.Validate(Nothing with { CustomMessage = "hi", UseDefaultMessage = true }).IsValid.Should().BeFalse();
        _validator.Validate(Nothing with { TimeZoneId = "Not/A/RealZone" }).IsValid.Should().BeFalse();
    }
}
