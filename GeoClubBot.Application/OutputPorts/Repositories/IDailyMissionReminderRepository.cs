using Entities;

namespace UseCases.OutputPorts.Repositories;

public interface IDailyMissionReminderRepository
{
    void AddReminder(DailyMissionReminder reminder);

    /// <summary>Read all of a user's reminders (no tracking), ordered by local time. For listing/status.</summary>
    Task<List<DailyMissionReminder>> ReadRemindersAsync(ulong discordUserId, CancellationToken cancellationToken = default);

    /// <summary>Read all of a user's reminders as tracked entities, ordered by local time. For add/clear.</summary>
    Task<List<DailyMissionReminder>> ReadRemindersForUpdateAsync(ulong discordUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read a single tracked reminder by its id, scoped to its owner so one user can't touch another's
    /// reminder. Returns null when it doesn't exist or isn't owned by <paramref name="discordUserId"/>.
    /// </summary>
    Task<DailyMissionReminder?> ReadReminderForUpdateAsync(Guid id, ulong discordUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read everyone's reminders as tracked entities. Which of them are due is worked out per time zone by
    /// the use case, not by the query.
    /// </summary>
    Task<List<DailyMissionReminder>> ReadAllRemindersForUpdateAsync(CancellationToken cancellationToken = default);

    void DeleteReminder(DailyMissionReminder reminder);
}
