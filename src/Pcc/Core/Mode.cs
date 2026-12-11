namespace Pcc.Core;

/// Active or paused. Paused stops the polling loops (sensors, media), closes the open streams (remote desktop, webcam) and the desktop
/// helper, to save CPU, RAM and network; remote access, routines and jobs keep working. In memory only: a restart is active again.
public sealed class Mode(Func<DateTimeOffset>? clock = null)
{
    readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    readonly Lock _gate = new();
    bool _paused;
    long? _until; // unix ms; null = until resumed
    TaskCompletionSource _change = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// Fired after every change, auto-resume included.
    public event Action? Changed;

    /// An expired pause ends here (auto-resume): the monitor loop waits in WaitActive, which reads this when the time comes.
    public bool Paused
    {
        get
        {
            bool expired, paused;
            lock (_gate)
            {
                expired = _paused && _until is { } u && _now().ToUnixTimeMilliseconds() >= u;
                if (expired) { _paused = false; _until = null; }
                paused = _paused;
            }
            if (expired) Changed?.Invoke();
            return paused;
        }
    }

    public long? Until { get { lock (_gate) return _paused ? _until : null; } }

    /// minutes: 1..1440, null = until resumed.
    public void Pause(int? minutes)
    {
        lock (_gate) { _paused = true; _until = minutes is { } m ? _now().AddMinutes(Math.Clamp(m, 1, 1440)).ToUnixTimeMilliseconds() : null; Wake(); }
        Changed?.Invoke();
    }

    public void Resume()
    {
        bool was;
        lock (_gate) { was = _paused; _paused = false; _until = null; Wake(); }
        if (was) Changed?.Invoke();
    }

    /// Helpers follow the service's state (sent with the tray sync); no event there.
    public void Mirror(bool paused, long? until) { lock (_gate) { _paused = paused; _until = paused ? until : null; Wake(); } }

    void Wake() { _change.TrySetResult(); _change = new(TaskCreationOptions.RunContinuationsAsynchronously); }

    /// For the polling loops: returns at once while active, sleeps without any timer tick while paused. True when it did sleep.
    public async Task<bool> WaitActive(CancellationToken ct)
    {
        for (var slept = false; ; slept = true)
        {
            if (!Paused) return slept;
            Task change;
            TimeSpan left;
            lock (_gate)
            {
                change = _change.Task;
                left = _until is { } u ? TimeSpan.FromMilliseconds(Math.Max(1, u - _now().ToUnixTimeMilliseconds())) : Timeout.InfiniteTimeSpan;
            }
            if (!Paused) return slept; // resumed between the check and the lock
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true); // nothing runs for a while: give the memory back
            try { await change.WaitAsync(left, ct); } catch (TimeoutException) { }
        }
    }

    public object State() { var p = Paused; return new { mode = p ? "paused" : "active", until = p ? Until : null }; }
}
