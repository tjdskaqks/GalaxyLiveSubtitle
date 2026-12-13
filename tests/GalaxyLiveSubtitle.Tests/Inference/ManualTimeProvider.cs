namespace GalaxyLiveSubtitle.Tests.Inference;

/// <summary>
/// Lightweight deterministic <see cref="TimeProvider"/> for unit-testing exact timer deadlines
/// (e.g., 3.4s vs 3.5s subtitle auto fade-out) in under 1 ms without real wall-clock sleeps.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _utcNow = new(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _utcNow;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var timer = new ManualTimer(this, callback, state, dueTime, period);
        lock (_lock)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    public void Advance(TimeSpan delta)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);

        DateTimeOffset targetTime;
        lock (_lock)
        {
            _utcNow += delta;
            targetTime = _utcNow;
        }

        while (true)
        {
            ManualTimer? nextToFire = null;
            lock (_lock)
            {
                foreach (var timer in _timers)
                {
                    if (timer.IsArmed && timer.NextFireAtUtc <= targetTime)
                    {
                        if (nextToFire is null || timer.NextFireAtUtc < nextToFire.NextFireAtUtc)
                        {
                            nextToFire = timer;
                        }
                    }
                }

                if (nextToFire is not null)
                {
                    nextToFire.MarkFired();
                }
            }

            if (nextToFire is null)
            {
                break;
            }

            nextToFire.InvokeCallback();
        }
    }

    private void Remove(ManualTimer timer)
    {
        lock (_lock)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class ManualTimer : ITimer
    {
        private readonly ManualTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private TimeSpan _period;
        private bool _disposed;

        public ManualTimer(
            ManualTimeProvider owner,
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            Change(dueTime, period);
        }

        public bool IsArmed { get; private set; }
        public DateTimeOffset NextFireAtUtc { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner._lock)
            {
                if (_disposed)
                {
                    return false;
                }

                _period = period;
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    IsArmed = false;
                    return true;
                }

                IsArmed = true;
                NextFireAtUtc = _owner._utcNow + dueTime;
                return true;
            }
        }

        public void MarkFired()
        {
            if (_period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero)
            {
                IsArmed = false;
            }
            else
            {
                NextFireAtUtc += _period;
            }
        }

        public void InvokeCallback() => _callback(_state);

        public void Dispose()
        {
            lock (_owner._lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                IsArmed = false;
            }

            _owner.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
