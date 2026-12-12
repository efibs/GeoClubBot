namespace UseCases.UseCases.AI.Ingestion;

/// <summary>
/// Remembers whether today's scheduled indexing run was cut short by the embedding provider, so the retry
/// job (<c>AI:IngestionRetrySchedule</c>) runs again later the same day only when there is a reason to.
///
/// The scheduled run is once a day. Twice in December 2026 Nvidia's free embedding model failed every
/// picture at that hour, the run stopped within a minute, and the rest of the day's allowance went unused.
///
/// Kept in memory, deliberately: a restart forgets it, and the next scheduled run starts afresh. Also the
/// gate both jobs pass, so a retry never overlaps a scheduled run that is still going.
/// </summary>
public sealed class IngestionRetryTracker(TimeProvider timeProvider)
{
    private readonly Lock _gate = new();
    private DateOnly? _day;
    private bool _owed;
    private int _retries;

    /// <summary>Held by whichever job is indexing.</summary>
    public SemaphoreSlim RunLock { get; } = new(1, 1);

    /// <summary>Records the scheduled run's outcome; it starts the day's retries afresh.</summary>
    public void RecordScheduledRun(IngestionReport report)
    {
        lock (_gate)
        {
            _day = Today();
            _owed = IsWorthRetrying(report);
            _retries = 0;
        }
    }

    /// <summary>
    /// True, and counted, when today's scheduled run (or the retry after it) was cut short by the provider
    /// and fewer than <paramref name="maxRetriesPerDay"/> retries have run today.
    /// </summary>
    public bool TryClaimRetry(int maxRetriesPerDay)
    {
        lock (_gate)
        {
            if (_day != Today() || !_owed || _retries >= maxRetriesPerDay)
            {
                return false;
            }

            _retries++;
            return true;
        }
    }

    /// <summary>Records a retry's outcome: one that went through leaves nothing for the next retry.</summary>
    public void RecordRetry(IngestionReport report)
    {
        lock (_gate)
        {
            if (_day == Today())
            {
                _owed = IsWorthRetrying(report);
            }
        }
    }

    /// <summary>
    /// Whether a later run the same day may get done what this one could not: the provider cut it short,
    /// and it was not the day's allowance that ran out, which a later run would find spent too.
    /// </summary>
    public static bool IsWorthRetrying(IngestionReport report) =>
        report.CutShortByProvider && !report.BudgetExhausted;

    private DateOnly Today() => DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
}
