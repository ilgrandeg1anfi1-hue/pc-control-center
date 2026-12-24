namespace Pcc.Remote;

/// Adapts the encoder bitrate to the network. Round trip = capture to the viewer's ack: when it rises above the
/// lowest value of the last 10 s, a queue is building somewhere, so the bitrate drops; after 2 s of calm it climbs back.
/// "Calm" scales with that lowest round trip (jitter grows with the path).
public sealed class RateControl
{
    readonly int _target, _min;
    readonly LinkedList<(double T, double Rtt)> _window = new(); // increasing Rtt: First is the 10 s minimum
    double _avg = -1, _lastDecision = double.MinValue, _calmSince, _floor, _lastProbe;
    bool _queued; // at the last decision

    public int Kbps { get; private set; }
    public int Target => _target;
    public int Min => _min;
    public double LossPct { get; private set; }

    /// Smoothed round trip, ms.
    public double Rtt => Math.Max(0, _avg);

    /// Frames that may be sent and not yet painted; beyond this the capture waits instead of piling up delay. A long path always has a few on the
    /// way, by distance alone: with 4 for everyone, 30 fps came out as 23 on 4G (130 ms).
    public int InFlight(int fps) => Math.Clamp(3 + (int)(Volatile.Read(ref _floor) * fps / 1000), 4, 16);

    public RateControl(int targetKbps)
    {
        _target = Kbps = targetKbps;
        _min = Math.Max(300, targetKbps / 10); // low enough to keep a 2 Mbit/s link without a queue at the 5 Mbit/s preset
    }

    /// A slow answer comes from a queue or from a longer path (Wi-Fi → 4G in the middle of a session): only emptying the queue tells them apart.
    /// Returns for how long, ms, to have one frame at a time on its way; the lowest round trip is measured again from there. 0 = no need.
    /// It also finds the queue of a link full since the start, already in that lowest round trip. held: share of the last second spent waiting for the viewer.
    public double Probe(double held, double now)
    {
        if (held <= 0.2 && !_queued || now - _lastProbe <= 8000) return 0;
        _lastProbe = now;
        _window.Clear();
        return Math.Max(150, 1.5 * Rtt);
    }

    double _late; // speed of the last large frame, bytes per ms, if that was slow

    /// Most bytes for one frame, a fifth of a second on this link; 0 = the link is fast, no limit. A page that changes all at once is one frame of
    /// 130-750 KB, and under 10 Mbit/s the picture stood still for up to a second: a smaller one comes sooner and the frames after it sharpen it.
    /// shortcut: kept until the settings change or the session ends, also if the link gets faster; measure it again if that ever shows.
    public int Page { get; private set; }

    /// size: bytes of an acknowledged frame; load: the same with those still on their way when it left. True when the link has just proved slow:
    /// two large frames in a row, because a single one may be a hiccup.
    public bool Arrived(int size, int load, double rtt)
    {
        if (size < 100_000 || Page > 0 || rtt <= _floor) return false; // equal: the only one in 10 s, there is nothing to compare it with
        var speed = load / (rtt - _floor);
        if (speed < 1250 && _late > 0) Page = (int)(200 * Math.Max(speed, _late));
        _late = speed < 1250 ? speed : 0;
        return Page > 0;
    }

    /// One acknowledged frame (ms, same clock) with optional observed loss %. Returns the new bitrate when it changes.
    /// burst: bytes beyond the usual size of a frame, in it and in those still on their way when it left. A page that changes all at once is late because
    /// it is large: only what it takes beyond that, at this bitrate, is a queue.
    public int? Sample(double rtt, double now, double lossPct = 0, int burst = 0)
    {
        if (!double.IsFinite(rtt) || !double.IsFinite(now)) return null;
        if (rtt < 0) rtt = 0;
        if (!double.IsFinite(lossPct) || lossPct < 0) lossPct = 0;
        if (lossPct > 100) lossPct = 100;
        LossPct = LossPct * 0.6 + lossPct * 0.4;
        if (burst > 0 && _window.First is { } least) rtt = Math.Max(Math.Min(rtt, least.Value.Rtt), rtt - burst * 8.0 / Kbps);
        while (_window.Count > 0 && _window.Last!.Value.Rtt >= rtt) _window.RemoveLast();
        _window.AddLast((now, rtt));
        while (_window.First!.Value.T < now - 10_000) _window.RemoveFirst();
        var floor = _window.First.Value.Rtt;
        Volatile.Write(ref _floor, floor);
        _avg = _avg < 0 ? rtt : _avg * 0.8 + rtt * 0.2;
        if (now - _lastDecision < 500) return null;
        _lastDecision = now;

        var queue = _avg - floor;
        // a long path jitters by a share of its round trip: on 4G through a relay (130 ms) a fixed 30 ms was never calm
        var calm = Math.Max(30, floor * 0.35);
        var next = Kbps;
        _queued = queue > Math.Max(80, calm * 2);
        // the loss comes from 40 probes, 10 s: one lost is 2.5% and stays in the figure that long. A mobile network loses a few by itself,
        // and going down for those took the picture to its floor in seconds: only above 10%, like WebRTC's own control
        if (LossPct >= 10) { next = Math.Max(_min, (int)(Kbps * (1 - LossPct / 200))); _calmSince = now; }
        else if (_queued) { next = Math.Max(_min, (int)(Kbps * 0.7)); _calmSince = now; }
        else if (queue > calm || LossPct >= 2) _calmSince = now;
        else if (now - _calmSince >= 2000 && LossPct < 1) next = Math.Min(_target, (int)(Kbps * 1.1) + 1);
        if (next == Kbps) return null;
        Kbps = next;
        return next;
    }

    /// Immediate congestion backoff when a video frame is dropped before reaching the decoder.
    public int? OnDrop(double now)
    {
        if (!double.IsFinite(now)) return null;
        _calmSince = now;
        var next = Math.Max(_min, (int)(Kbps * 0.8));
        if (next == Kbps) return null;
        _lastDecision = now;
        Kbps = next;
        return next;
    }
}

/// Steps resolution and frame rate down when the bitrate is stuck at its floor (the link cannot carry even that:
/// fewer, smaller frames look better than a smeared full-size picture) and back up once the link has room again.
/// Level 0 = as configured, 1 = at most 720p / 30 fps, 2 = at most 540p / 20 fps.
public sealed class Adapt
{
    public static readonly (int MaxH, int Fps)[] Levels = [(int.MaxValue, int.MaxValue), (720, 30), (540, 20)];
    const double Down = 5_000, MaxUpWait = 240_000;
    double _floorSince = -1, _roomSince = -1, _lastUp = double.MinValue, _upWait = 30_000;

    public int Level { get; private set; }

    /// Fed with every bitrate decision's state; returns the new level when it changes.
    public int? Update(int kbps, int min, int target, double now)
    {
        _floorSince = kbps <= min ? (_floorSince < 0 ? now : _floorSince) : -1;
        _roomSince = kbps >= target * 0.9 ? (_roomSince < 0 ? now : _roomSince) : -1;
        if (_floorSince >= 0 && now - _floorSince >= Down && Level < Levels.Length - 1)
        {
            // a step up that did not hold: wait twice as long before the next one, so the picture does not keep flipping
            if (now - _lastUp < 120_000) _upWait = Math.Min(MaxUpWait, _upWait * 2);
            _floorSince = _roomSince = -1;
            return ++Level;
        }
        if (_roomSince >= 0 && now - _roomSince >= _upWait && Level > 0)
        {
            _lastUp = now;
            _floorSince = _roomSince = -1;
            return --Level;
        }
        return null;
    }

    public static StreamConfig Apply(StreamConfig cfg, int level) =>
        level == 0 ? cfg : cfg with { MaxH = Math.Min(cfg.MaxH, Levels[level].MaxH), MaxW = Math.Min(cfg.MaxW, Levels[level].MaxH * 16 / 9), Fps = Math.Min(cfg.Fps, Levels[level].Fps) };
}
