using FluentValidation;

namespace UseCases.UseCases.DailyMissionReminder.Validators;

public sealed class AddDailyMissionReminderCommandValidator : AbstractValidator<AddDailyMissionReminderCommand>
{
    public AddDailyMissionReminderCommandValidator()
    {
        RuleFor(x => x.DiscordUserId)
            .GreaterThan(0ul).WithMessage("Discord user id must be greater than zero.");

        RuleFor(x => x.TimeZoneId).MustBeKnownTimeZone();
        RuleFor(x => x.CustomMessage).MustFitAsMessage();
    }
}
