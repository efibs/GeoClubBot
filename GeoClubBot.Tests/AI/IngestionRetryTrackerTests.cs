using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using UseCases.UseCases.AI.Ingestion;
using Xunit;

namespace GeoClubBot.Tests.AI;

public sealed class IngestionRetryTrackerTests
{
    private static readonly IngestionReport WentThrough = new(25, 20, 5, 0, 0, 0, BudgetExhausted: false);

    private static readonly IngestionReport StoppedByProvider = new(0, 0, 0, 0, 0, 0, BudgetExhausted: false,
        EmbeddingFailed: 3, EmbedderUnavailable: true);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 5, 1, 0, TimeSpan.Zero));

    [Fact]
    public void RetriesNothing_BeforeTheScheduledRunWasSeen()
    {
        // A restart forgets the day's run: there is nothing to say it was cut short.
        new IngestionRetryTracker(_time).TryClaimRetry(3).Should().BeFalse();
    }

    [Fact]
    public void RetriesNothing_WhenTheScheduledRunWentThrough()
    {
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(WentThrough);

        tracker.TryClaimRetry(3).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(CutShortRuns))]
    public void Retries_WhenTheProviderCutTheScheduledRunShort(IngestionReport report)
    {
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(report);

        tracker.TryClaimRetry(3).Should().BeTrue();
    }

    public static TheoryData<IngestionReport> CutShortRuns() =>
    [
        StoppedByProvider,
        WentThrough with { RateLimited = true },
        WentThrough with { EmbeddingFailed = 1 },
        WentThrough with { PicturesPaused = true }
    ];

    [Fact]
    public void RetriesNothing_WhenTheAllowanceRanOut_EvenIfTheProviderFailedToo()
    {
        // A later run would find the same day's allowance spent.
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(StoppedByProvider with { BudgetExhausted = true });

        tracker.TryClaimRetry(3).Should().BeFalse();
    }

    [Fact]
    public void RetriesAtMostTheDaysLimit_WhileEachRetryIsCutShortToo()
    {
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(StoppedByProvider);

        for (var retry = 0; retry < 3; retry++)
        {
            tracker.TryClaimRetry(3).Should().BeTrue();
            tracker.RecordRetry(StoppedByProvider);
        }

        tracker.TryClaimRetry(3).Should().BeFalse();
    }

    [Fact]
    public void StopsRetrying_OnceARetryWentThrough()
    {
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(StoppedByProvider);

        tracker.TryClaimRetry(3).Should().BeTrue();
        tracker.RecordRetry(WentThrough);

        tracker.TryClaimRetry(3).Should().BeFalse();
    }

    [Fact]
    public void KeepsRetrying_WhenARetryFailedBeforeReporting()
    {
        // A retry that threw recorded nothing: the day is still owed, and that retry still counted.
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(StoppedByProvider);

        tracker.TryClaimRetry(2).Should().BeTrue();
        tracker.TryClaimRetry(2).Should().BeTrue();
        tracker.TryClaimRetry(2).Should().BeFalse();
    }

    [Fact]
    public void RetriesNothing_OnTheNextDay()
    {
        // The next day has a scheduled run of its own, which starts the retries afresh.
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(StoppedByProvider);

        _time.Advance(TimeSpan.FromDays(1));

        tracker.TryClaimRetry(3).Should().BeFalse();

        tracker.RecordScheduledRun(StoppedByProvider);
        tracker.TryClaimRetry(3).Should().BeTrue();
    }

    [Fact]
    public void RetriesNothing_WhenTheLimitIsZero()
    {
        var tracker = new IngestionRetryTracker(_time);
        tracker.RecordScheduledRun(StoppedByProvider);

        tracker.TryClaimRetry(0).Should().BeFalse();
    }
}
