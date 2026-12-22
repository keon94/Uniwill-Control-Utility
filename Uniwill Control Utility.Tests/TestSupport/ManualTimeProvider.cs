using System;

namespace Uniwill_Control_Utility.Tests;

/// <summary>
/// Shared fake clock for cache-freshness tests: time advances only when the
/// test says so, so staleness budgets are asserted deterministically instead
/// of by sleeping (the app-suite clock budget is the engine-metrics freshness
/// gate, the snapshot max age, and every stale-while-revalidate revalidation).
/// Timers created from it fire inside <see cref="Advance"/>, on the calling thread:
/// a test never waits for a thread-pool thread. A due time of zero fires on the next
/// call, <c>Advance(TimeSpan.Zero)</c> included.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _utcNow;

    public ManualTimeProvider(DateTimeOffset utcNow)
    {
        _utcNow = utcNow;
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, () => callback(state));
        timer.Change(dueTime, period);
        _timers.Add(timer);
        return timer;
    }

    public void Advance(TimeSpan amount)
    {
        _utcNow += amount;
        foreach (ManualTimer timer in _timers.ToArray())
            timer.FireWhileDue();
    }

    private sealed class ManualTimer(ManualTimeProvider clock, Action callback) : ITimer
    {
        private DateTimeOffset? _due;
        private TimeSpan _period;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._utcNow + dueTime;
            _period = period;
            return true;
        }

        public void FireWhileDue()
        {
            while (_due <= clock._utcNow)
            {
                _due = _period > TimeSpan.Zero ? _due + _period : null;
                callback();
            }
        }

        public void Dispose()
        {
            _due = null;
            clock._timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
