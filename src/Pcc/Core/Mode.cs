namespace Pcc.Core;

/// Active or paused. Paused stops the polling loops (sensors, media), closes the open streams (remote desktop, webcam) and the desktop
/// helper, to save CPU, RAM and network; remote access, routines and jobs keep working. When given a Db (service/run), persists across same-boot restarts and clears after a PC reboot.
public sealed class Mode
{
    readonly Func<DateTimeOffset> _now;
    readonly Func<long> _boot;
    readonly Db? _db;
    readonly Lock _gate = new();
    bool _paused;
    long? _until; // unix ms; null = until resumed
    int _gcPending;
    bool _hasViewers = true;
    TaskCompletionSource _change = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool HasViewers
    {
        get => Volatile.Read(ref _hasViewers);
        set => Volatile.Write(ref _hasViewers, value);
    }

    public Mode(Func<DateTimeOffset>? clock = null, Db? db = null, Func<long>? bootTime = null)
    {
        _now = clock ?? (() => DateTimeOffset.UtcNow);
        _boot = bootTime ?? (() => Pcc.Power.Away.BootTime(_now().ToUnixTimeMilliseconds(), Environment.TickCount64));
        _db = db;
        if (db is not null && db.Get("mode_paused") == "1")
        {
            long? until = long.TryParse(db.Get("mode_until"), out var u) ? u : null;
            long? savedBoot = long.TryParse(db.Get("mode_boot"), out var b) ? b : null;
            var sameBoot = savedBoot is { } sb && !Pcc.Power.Away.Rebooted(sb, _boot());
            if (sameBoot && (until is null || until > _now().ToUnixTimeMilliseconds())) { _paused = true; _until = until; }
            else Persist(false, null);
        }
    }

    void Persist(bool paused, long? until)
    {
        if (_db is null) return;
        try
        {
            _db.Set("mode_paused", paused ? "1" : null);
            _db.Set("mode_until", paused && until is { } u ? u.ToString() : null);
            _db.Set("mode_boot", paused ? _boot().ToString() : null);
        }
        catch { }
    }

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
                if (expired) { _paused = false; _until = null; Wake(); } // the clock may have jumped (sleep): the loops would wait out the old time
                paused = _paused;
            }
            if (expired) { Persist(false, null); Changed?.Invoke(); }
            return paused;
        }
    }

    public long? Until { get { lock (_gate) return _paused ? _until : null; } }

    /// minutes: 1..1440, null = until resumed.
    public void Pause(int? minutes)
    {
        long? until;
        lock (_gate) { _paused = true; until = _until = minutes is { } m ? _now().AddMinutes(Math.Clamp(m, 1, 1440)).ToUnixTimeMilliseconds() : null; Interlocked.Exchange(ref _gcPending, 1); Wake(); }
        Persist(true, until);
        Changed?.Invoke();
    }

    public void Resume()
    {
        bool was;
        lock (_gate) { was = _paused; _paused = false; _until = null; Wake(); }
        if (was) { Persist(false, null); Changed?.Invoke(); }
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
                // Clamp wait to 24 h so a backward clock jump or corrupted DB timestamp never exceeds Timer's ~49.7-day limit.
                left = _until is { } u ? TimeSpan.FromMilliseconds(Math.Clamp(u - _now().ToUnixTimeMilliseconds(), 1, 86_400_000L)) : Timeout.InfiniteTimeSpan;
            }
            if (!Paused) return slept; // resumed between the check and the lock
            if (Interlocked.Exchange(ref _gcPending, 0) == 1)
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true); // compact once per pause transition
            try { await change.WaitAsync(left, ct); } catch (TimeoutException) { }
        }
    }

    public object State() { var p = Paused; return new { mode = p ? "paused" : "active", until = p ? Until : null }; }
}
