using Constants;
using Microsoft.Extensions.Configuration;
using Quartz;
using UseCases.OutputPorts.AI;

namespace Infrastructure.OutputAdapters.Scheduling;

/// <summary>
/// The daily question's schedule (#577), read from the same keys as the job that posts it:
/// <c>AI:QuizDailySchedule</c> in <c>AI:QuizDailyTimeZone</c> (UTC when empty).
/// </summary>
public sealed class CronQuizDailySchedule : IQuizDailySchedule
{
    private readonly CronExpression _expression;
    private readonly TimeZoneInfo _timeZone;

    public CronQuizDailySchedule(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var timeZoneId = configuration.GetValue<string>(ConfigKeys.AiQuizDailyTimeZoneConfigurationKey);
        _timeZone = string.IsNullOrWhiteSpace(timeZoneId) ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        _expression = new CronExpression(
            configuration.GetValue<string>(ConfigKeys.AiQuizDailyCronScheduleConfigurationKey)
            ?? throw new InvalidOperationException($"'{ConfigKeys.AiQuizDailyCronScheduleConfigurationKey}' is not set."),
            _timeZone);
    }

    public DateOnly DayOf(DateTimeOffset nowUtc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, _timeZone).DateTime);

    // A schedule that never fires again reveals a day later, as a schedule of once a day would.
    public DateTimeOffset NextAfter(DateTimeOffset nowUtc) => _expression.GetNextValidTimeAfter(nowUtc) ?? nowUtc.AddDays(1);
}
