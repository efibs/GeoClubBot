namespace UseCases.UseCases.ReleaseNotes;

/// <summary>
/// One release-notes step at a time (#573): the start-up run, the scheduled run and an admin's button could
/// otherwise each draft the same version, or publish a draft another admin is discarding.
/// </summary>
internal static class ReleaseNotesLock
{
    public static readonly SemaphoreSlim Semaphore = new(1, 1);
}
