using Constants;
using FluentValidation;

namespace UseCases.UseCases.DailyMissionReminder.Validators;

/// <summary>What holds for a reminder's time zone and message, whether it is added or edited.</summary>
internal static class ReminderRules
{
    public static void MustBeKnownTimeZone<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .MaximumLength(StringLengthConstants.TimeZoneIdMaxLength)
            .WithMessage($"Time zone id must be at most {StringLengthConstants.TimeZoneIdMaxLength} characters.")
            .Must(id => string.IsNullOrWhiteSpace(id) || TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out _))
            .WithMessage("I don't know that time zone. Please pick one from the list, e.g. Europe/Berlin or America/New_York.");

    public static void MustFitAsMessage<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .MaximumLength(StringLengthConstants.DailyMissionReminderCustomMessageMaxLength)
            .WithMessage($"Custom message must be at most {StringLengthConstants.DailyMissionReminderCustomMessageMaxLength} characters.");
}
