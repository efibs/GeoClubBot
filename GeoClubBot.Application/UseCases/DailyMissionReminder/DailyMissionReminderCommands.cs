using Configuration;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;
using DomainDailyMissionReminder = Entities.DailyMissionReminder;

namespace UseCases.UseCases.DailyMissionReminder;

/// <summary>Whether an <see cref="AddDailyMissionReminderCommand"/> created a new reminder or updated one at the same time.</summary>
public enum AddReminderOutcome
{
    Added,
    Updated
}

/// <summary>
/// Result of adding a reminder. The reminder is always persisted; <see cref="DmDelivery"/> reports
/// the confirmation/test DM delivery separately (success, an <see cref="ErrorType.Forbidden"/> error
/// when the user has DMs disabled, or an <see cref="ErrorType.Unexpected"/> transient failure) so the
/// caller can tell the user to enable DMs without treating a failed DM as a failed add.
/// <see cref="Example"/> is the reminder as it reads with everything still to do; null when the
/// configuration leaves nothing to remind of.
/// </summary>
public sealed record AddReminderResult(
    Guid ReminderId, AddReminderOutcome Outcome, Result DmDelivery, string TimeZoneId, string? Example);

/// <summary>The reminder after an edit, when it fires next, and an example as in <see cref="AddReminderResult"/>.</summary>
public sealed record EditReminderResult(TimeOnly LocalTime, string? TimeZoneId, DateTimeOffset NextAt, string? Example);

/// <summary>
/// Adds a new daily mission reminder for the caller (or updates the message of an existing reminder at
/// the same time) and sends a confirmation/test DM. Fails with <see cref="ErrorType.Conflict"/> when the
/// user already has the maximum number of reminders and is adding at a new time. Without a time zone, that
/// of the caller's last reminder is used; when there is none, fails with <see cref="ErrorType.Validation"/>
/// (<see cref="DailyMissionReminderHandlers.TimeZoneNeededCode"/>) rather than guessing one.
/// </summary>
public sealed record AddDailyMissionReminderCommand(
    ulong DiscordUserId,
    TimeOnly LocalTime,
    string? TimeZoneId,
    string? CustomMessage) : ICommand<Result<AddReminderResult>>;

/// <summary>
/// Changes one of the caller's reminders; what is null stays as it is. Fails with
/// <see cref="ErrorType.Conflict"/> when another of their reminders is at the new time already.
/// </summary>
public sealed record EditDailyMissionReminderCommand(
    ulong DiscordUserId,
    Guid ReminderId,
    TimeOnly? LocalTime = null,
    string? TimeZoneId = null,
    string? CustomMessage = null,
    bool UseDefaultMessage = false) : ICommand<Result<EditReminderResult>>;

/// <summary>Removes a single reminder owned by the caller.</summary>
public sealed record RemoveDailyMissionReminderCommand(ulong DiscordUserId, Guid ReminderId) : ICommand<Result>;

/// <summary>Removes all of the caller's reminders.</summary>
public sealed record ClearDailyMissionRemindersCommand(ulong DiscordUserId) : ICommand<Result>;

/// <summary>Lists all of the caller's reminders, ordered by time.</summary>
public sealed record ListDailyMissionRemindersQuery(ulong DiscordUserId) : IQuery<IReadOnlyList<DomainDailyMissionReminder>>;

public sealed partial class DailyMissionReminderHandlers(
    IDailyMissionReminderRepository reminders,
    IDiscordDirectMessageAccess directMessageAccess,
    IClubMemberRepository members,
    ISender mediator,
    IOptions<DailyMissionReminderConfiguration> config,
    IOptions<MissionBoardConfiguration> missionBoardConfig,
    IOptions<GeoGuessrConfiguration> geoGuessrConfig,
    TimeProvider timeProvider,
    ILogger<DailyMissionReminderHandlers> logger)
    : IRequestHandler<AddDailyMissionReminderCommand, Result<AddReminderResult>>,
      IRequestHandler<EditDailyMissionReminderCommand, Result<EditReminderResult>>,
      IRequestHandler<RemoveDailyMissionReminderCommand, Result>,
      IRequestHandler<ClearDailyMissionRemindersCommand, Result>,
      IRequestHandler<ListDailyMissionRemindersQuery, IReadOnlyList<DomainDailyMissionReminder>>
{
    /// <summary>The caller gave no time zone and none can be taken from their reminders.</summary>
    public const string TimeZoneNeededCode = "daily_mission_reminder.time_zone_needed";

    public async Task<Result<AddReminderResult>> Handle(AddDailyMissionReminderCommand request, CancellationToken cancellationToken)
    {
        var existing = await reminders.ReadRemindersForUpdateAsync(request.DiscordUserId, cancellationToken).ConfigureAwait(false);

        var timeZoneId = string.IsNullOrWhiteSpace(request.TimeZoneId) ? LastTimeZoneOf(existing) : request.TimeZoneId.Trim();
        if (timeZoneId is null)
        {
            return Error.Validation(
                TimeZoneNeededCode,
                "Which time zone is that time in? Please give yours, e.g. Europe/Berlin, or UTC if you prefer that.");
        }

        var customMessage = string.IsNullOrWhiteSpace(request.CustomMessage) ? null : request.CustomMessage.Trim();

        // Adding at a time the user already has updates that reminder instead of creating a duplicate.
        var sameTime = existing.FirstOrDefault(r => ReminderSchedule.IsSameTime(
            r.LocalTime, r.TimeZoneId, request.LocalTime, timeZoneId, timeProvider.GetUtcNow()));

        DomainDailyMissionReminder reminder;
        AddReminderOutcome outcome;
        if (sameTime is not null)
        {
            Change(sameTime, request.LocalTime, timeZoneId, customMessage);
            reminder = sameTime;
            outcome = AddReminderOutcome.Updated;
            LogReminderUpdated(request.DiscordUserId, request.LocalTime, timeZoneId);
        }
        else
        {
            var maxReminders = config.Value.MaxRemindersPerUser;
            if (existing.Count >= maxReminders)
            {
                LogReminderLimitReached(request.DiscordUserId, maxReminders);
                return Error.Conflict(
                    "daily_mission_reminder.limit_reached",
                    $"You already have the maximum of {maxReminders} daily reminders. Remove one before adding another.");
            }

            reminder = DomainDailyMissionReminder.Create(
                request.DiscordUserId, request.LocalTime, timeZoneId, customMessage);
            reminders.AddReminder(reminder);
            outcome = AddReminderOutcome.Added;
            LogReminderCreated(request.DiscordUserId, request.LocalTime, timeZoneId);
        }

        var example = await BuildExampleAsync(request.DiscordUserId, customMessage, cancellationToken).ConfigureAwait(false);

        var dmResult = await directMessageAccess
            .SendDirectMessageAsync(
                request.DiscordUserId, BuildConfirmationMessage(request.LocalTime, timeZoneId, example), cancellationToken)
            .ConfigureAwait(false);

        if (dmResult.IsSuccess)
        {
            LogTestDmSent(request.DiscordUserId);
        }
        else
        {
            LogTestDmFailed(request.DiscordUserId, dmResult.Error.Code);
        }

        return new AddReminderResult(reminder.Id, outcome, dmResult, timeZoneId, example);
    }

    public async Task<Result<EditReminderResult>> Handle(EditDailyMissionReminderCommand request, CancellationToken cancellationToken)
    {
        var existing = await reminders.ReadRemindersForUpdateAsync(request.DiscordUserId, cancellationToken).ConfigureAwait(false);

        var reminder = existing.FirstOrDefault(r => r.Id == request.ReminderId);
        if (reminder is null)
        {
            LogNoReminderFound(request.DiscordUserId);
            return Error.NotFound(
                "daily_mission_reminder.not_found",
                "That daily reminder does not exist.");
        }

        var now = timeProvider.GetUtcNow();
        var localTime = request.LocalTime ?? reminder.LocalTime;
        var timeZoneId = string.IsNullOrWhiteSpace(request.TimeZoneId) ? reminder.TimeZoneId : request.TimeZoneId.Trim();

        // Only a move can collide: two reminders a clock change made coincide may still get a new message.
        if ((localTime != reminder.LocalTime || timeZoneId != reminder.TimeZoneId)
            && existing.Any(other => other != reminder
                && ReminderSchedule.IsSameTime(other.LocalTime, other.TimeZoneId, localTime, timeZoneId, now)))
        {
            return Error.Conflict(
                "daily_mission_reminder.time_taken",
                $"You already have another reminder at {localTime:HH\\:mm} ({timeZoneId ?? "UTC"}). Edit or remove that one instead.");
        }

        var customMessage = request.UseDefaultMessage
            ? null
            : string.IsNullOrWhiteSpace(request.CustomMessage) ? reminder.CustomMessage : request.CustomMessage.Trim();

        Change(reminder, localTime, timeZoneId, customMessage);
        LogReminderUpdated(request.DiscordUserId, localTime, timeZoneId ?? "UTC");

        return new EditReminderResult(
            localTime,
            timeZoneId,
            ReminderSchedule.NextOccurrence(reminder, now).At,
            await BuildExampleAsync(request.DiscordUserId, customMessage, cancellationToken).ConfigureAwait(false));
    }

    // Keeps today's reminder marked as sent, so that a change never sends it a second time.
    private static void Change(
        DomainDailyMissionReminder reminder, TimeOnly localTime, string? timeZoneId, string? customMessage)
    {
        var lastSent = ReminderSchedule.LastSentDateIn(reminder, timeZoneId);
        reminder.UpdateSchedule(localTime, timeZoneId, customMessage);

        if (lastSent is { } date)
        {
            reminder.MarkSent(date);
        }
    }

    /// <summary>
    /// The time zone of the reminder added last. Reminders without one do not count: nobody chose UTC for
    /// them. Those from before ids told their age only count when they agree on a zone.
    /// </summary>
    private static string? LastTimeZoneOf(IEnumerable<DomainDailyMissionReminder> existing)
    {
        var withZone = existing.Where(r => !string.IsNullOrWhiteSpace(r.TimeZoneId)).ToList();
        if (withZone.Where(r => r.Id.Version == 7).MaxBy(r => r.Id) is { } newest)
        {
            return newest.TimeZoneId;
        }

        var zones = withZone.Select(r => r.TimeZoneId).Distinct().ToList();
        return zones.Count == 1 ? zones[0] : null;
    }

    /// <summary>
    /// The reminder as this member gets it with everything still to do. The numbers of the board are made
    /// up, but it names missions only as far as their reminders can.
    /// </summary>
    private async Task<string?> BuildExampleAsync(ulong discordUserId, string? customMessage, CancellationToken cancellationToken)
    {
        var progress = new ReminderProgress(
            ChallengeDone: false,
            await ExampleMissionStateAsync(discordUserId, cancellationToken).ConfigureAwait(false),
            FreeCount: 5,
            BoardNumber: 3,
            NextClaimReset: missionBoardConfig.Value.FallbackClaimCycleStart(timeProvider.GetUtcNow()).AddDays(1));

        return ReminderOutstandingText.Build(progress, config.Value) is { } outstandingText
            ? ReminderMessage.Render(customMessage, outstandingText, config.Value)
            : null;
    }

    private async Task<ReminderMissionState> ExampleMissionStateAsync(ulong discordUserId, CancellationToken cancellationToken)
    {
        var linkedUser = await mediator
            .Send(new GetLinkedGeoGuessrUserQuery(discordUserId), cancellationToken)
            .ConfigureAwait(false);
        if (linkedUser.IsFailure)
        {
            return ReminderMissionState.Unlinked;
        }

        var member = await members
            .ReadClubMemberByUserIdAsync(linkedUser.Value.UserId, cancellationToken)
            .ConfigureAwait(false);

        return member?.ClubId is { } clubId
               && geoGuessrConfig.Value.Clubs.Any(c => c.ClubId == clubId && c.RemindMissions != false)
            ? ReminderMissionState.ClaimAvailable
            : ReminderMissionState.Unknown;
    }

    private static string BuildConfirmationMessage(TimeOnly localTime, string timeZoneId, string? example) =>
        "✅ Your daily reminder is now set up!\n" +
        $"Time: **{localTime:HH\\:mm}** ({timeZoneId})\n\n" +
        "This is a confirmation message — you'll receive your reminder here each day at the scheduled "
        + "time, unless you've already kept your streak and claimed a club mission."
        + ReminderMessage.QuoteExample(example);

    public async Task<Result> Handle(RemoveDailyMissionReminderCommand request, CancellationToken cancellationToken)
    {
        var existing = await reminders
            .ReadReminderForUpdateAsync(request.ReminderId, request.DiscordUserId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            LogNoReminderFound(request.DiscordUserId);
            return Error.NotFound(
                "daily_mission_reminder.not_found",
                "That daily reminder does not exist.");
        }

        reminders.DeleteReminder(existing);
        LogReminderStopped(request.DiscordUserId);
        return Result.Success();
    }

    public async Task<Result> Handle(ClearDailyMissionRemindersCommand request, CancellationToken cancellationToken)
    {
        var existing = await reminders.ReadRemindersForUpdateAsync(request.DiscordUserId, cancellationToken).ConfigureAwait(false);

        if (existing.Count == 0)
        {
            LogNoReminderFound(request.DiscordUserId);
            return Error.NotFound(
                "daily_mission_reminder.not_found",
                "No daily reminders are configured for this Discord user.");
        }

        foreach (var reminder in existing)
        {
            reminders.DeleteReminder(reminder);
        }

        LogRemindersCleared(request.DiscordUserId, existing.Count);
        return Result.Success();
    }

    public async Task<IReadOnlyList<DomainDailyMissionReminder>> Handle(ListDailyMissionRemindersQuery request, CancellationToken cancellationToken) =>
        await reminders.ReadRemindersAsync(request.DiscordUserId, cancellationToken).ConfigureAwait(false);

    [LoggerMessage(LogLevel.Information, "Daily mission reminder updated for user {DiscordUserId} at {LocalTime} ({TimeZone}).")]
    partial void LogReminderUpdated(ulong discordUserId, TimeOnly localTime, string timeZone);

    [LoggerMessage(LogLevel.Information, "Daily mission reminder created for user {DiscordUserId} at {LocalTime} ({TimeZone}).")]
    partial void LogReminderCreated(ulong discordUserId, TimeOnly localTime, string timeZone);

    [LoggerMessage(LogLevel.Information, "User {DiscordUserId} tried to add a reminder but is already at the limit of {MaxReminders}.")]
    partial void LogReminderLimitReached(ulong discordUserId, int maxReminders);

    [LoggerMessage(LogLevel.Debug, "No daily mission reminder found for user {DiscordUserId}.")]
    partial void LogNoReminderFound(ulong discordUserId);

    [LoggerMessage(LogLevel.Information, "Daily mission reminder stopped for user {DiscordUserId}.")]
    partial void LogReminderStopped(ulong discordUserId);

    [LoggerMessage(LogLevel.Information, "Cleared {Count} daily mission reminders for user {DiscordUserId}.")]
    partial void LogRemindersCleared(ulong discordUserId, int count);

    [LoggerMessage(LogLevel.Debug, "Confirmation DM sent to user {DiscordUserId} after adding daily mission reminder.")]
    partial void LogTestDmSent(ulong discordUserId);

    [LoggerMessage(LogLevel.Warning, "Failed to send confirmation DM to user {DiscordUserId} after adding daily mission reminder ({ErrorCode}).")]
    partial void LogTestDmFailed(ulong discordUserId, string errorCode);
}
