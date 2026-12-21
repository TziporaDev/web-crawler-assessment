namespace Crawler.Tests;

/// <summary>A clock whose timers fire only when the test calls <see cref="Advance"/>.</summary>
public class ManualTimeProvider : TimeProvider
{
    private readonly List<FakeTimer> _timers = [];
    private TimeSpan _elapsed;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new FakeTimer(this, callback, state);
        timer.Change(dueTime, period);
        lock (_timers)
        {
            _timers.Add(timer);
        }
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        FakeTimer[] due;
        lock (_timers)
        {
            _elapsed += by;
            due = _timers.Where(timer => timer.DueAt <= _elapsed).ToArray();
        }
        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    private sealed class FakeTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public TimeSpan? DueAt { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner._elapsed + dueTime;
            return true;
        }

        public void Fire()
        {
            DueAt = null; // fires once: the cancellation timer has no period
            callback(state);
        }

        public void Dispose() => DueAt = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
