using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace GeoClubBot.Tests.GeoGuessrSocket;

/// <summary>
/// A fake clock that knows which timers the code under test has running. The code starts its timers on
/// other threads, so moving the clock blindly lets it run past a wait that hasn't started yet; that wait
/// then ends late in fake time, whenever the machine is busy (#688).
/// </summary>
internal sealed class FakeClock(DateTimeOffset startDateTime) : FakeTimeProvider(startDateTime)
{
    /// <summary>How long the code gets in real time before a wait counts as failed.</summary>
    private static readonly TimeSpan RealTimeLimit = TimeSpan.FromSeconds(20);

    private readonly ConcurrentDictionary<ObservedTimer, DateTimeOffset> _dueTimes = new();

    // Held while the clock moves and while a timer starts, so the clock never passes a timer that is just being noted.
    private readonly Lock _moving = new();

    /// <summary>
    /// Waits for <paramref name="condition"/>, moving the clock only from one running timer to the next and
    /// at most <paramref name="maxFakeTime"/> on. With no timer due by then the clock stands still, and the
    /// code gets real time to react or to start its next timer.
    /// </summary>
    public async Task EventuallyAsync(Func<bool> condition, TimeSpan maxFakeTime)
    {
        var limit = GetUtcNow() + maxFakeTime;
        await UntilAsync(condition, () => MoveToNextTimer(limit), $"The condition didn't hold within {maxFakeTime} of fake time.");
    }

    /// <summary>Waits, with the clock standing still, until the code has started a timer due in exactly <paramref name="dueTime"/>.</summary>
    public Task TimerStartedAsync(TimeSpan dueTime)
    {
        var due = GetUtcNow() + dueTime;
        return UntilAsync(() => _dueTimes.Values.Contains(due), () => { }, $"No timer due in {dueTime} was started.");
    }

    /// <summary>
    /// Advances the clock by <paramref name="total"/> in small steps, letting the code react between them.
    /// Wait for the timer that matters with <see cref="TimerStartedAsync"/> first.
    /// </summary>
    public async Task AdvanceSlowlyAsync(TimeSpan total, TimeSpan? step = null)
    {
        var stepSize = step ?? TimeSpan.FromSeconds(1);
        for (var advanced = TimeSpan.Zero; advanced < total; advanced += stepSize)
        {
            await Task.Delay(1);
            lock (_moving)
            {
                Advance(stepSize);
            }
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ObservedTimer(this, callback, state);
        lock (_moving)
        {
            timer.Start(base.CreateTimer(timer.Fire, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan), dueTime, period);
        }

        return timer;
    }

    private static async Task UntilAsync(Func<bool> condition, Action between, string failure)
    {
        var realDeadline = DateTime.UtcNow + RealTimeLimit;
        while (!condition())
        {
            if (DateTime.UtcNow > realDeadline)
            {
                throw new TimeoutException(failure);
            }

            await Task.Delay(2);
            if (!condition())
            {
                between();
            }
        }
    }

    private void MoveToNextTimer(DateTimeOffset limit)
    {
        lock (_moving)
        {
            var now = GetUtcNow();
            var next = _dueTimes.Values.Where(due => due > now && due <= limit).Order().FirstOrDefault(now);
            if (next > now)
            {
                Advance(next - now);
            }
        }
    }

    private sealed class ObservedTimer(FakeClock clock, TimerCallback callback, object? state) : ITimer
    {
        private ITimer _timer = null!;
        private TimeSpan _period;
        private volatile bool _disposed;

        public void Start(ITimer timer, TimeSpan dueTime, TimeSpan period)
        {
            _timer = timer;
            Change(dueTime, period);
        }

        public void Fire(object? _)
        {
            Note(_period > TimeSpan.Zero ? _period : Timeout.InfiniteTimeSpan);
            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._moving)
            {
                _period = period;
                Note(dueTime);
                return _timer.Change(dueTime, period);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            clock._dueTimes.TryRemove(this, out _);
            _timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        private void Note(TimeSpan dueTime)
        {
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                clock._dueTimes.TryRemove(this, out _);
            }
            else
            {
                clock._dueTimes[this] = clock.GetUtcNow() + dueTime;

                // Disposed on another thread while firing: the removal may have come before the line above.
                if (_disposed)
                {
                    clock._dueTimes.TryRemove(this, out _);
                }
            }
        }
    }
}
