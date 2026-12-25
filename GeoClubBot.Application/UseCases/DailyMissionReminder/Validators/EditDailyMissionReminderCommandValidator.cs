using FluentValidation;

namespace UseCases.UseCases.DailyMissionReminder.Validators;

public sealed class EditDailyMissionReminderCommandValidator : AbstractValidator<EditDailyMissionReminderCommand>
{
    public EditDailyMissionReminderCommandValidator()
    {
        RuleFor(x => x.DiscordUserId)
            .GreaterThan(0ul).WithMessage("Discord user id must be greater than zero.");

        RuleFor(x => x.TimeZoneId).MustBeKnownTimeZone();
        RuleFor(x => x.CustomMessage).MustFitAsMessage();

        RuleFor(x => x)
            .Must(x => x.LocalTime is not null || x.UseDefaultMessage
                || !string.IsNullOrWhiteSpace(x.TimeZoneId) || !string.IsNullOrWhiteSpace(x.CustomMessage))
            .WithMessage("Please give what to change: the time, the time zone or the message.");

        RuleFor(x => x)
            .Must(x => !x.UseDefaultMessage || string.IsNullOrWhiteSpace(x.CustomMessage))
            .WithMessage("Please give either your own message or the default one, not both.");
    }
}
