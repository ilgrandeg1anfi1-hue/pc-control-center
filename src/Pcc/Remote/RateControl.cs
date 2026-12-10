namespace Pcc.Remote;

/// Adapts the encoder bitrate to the network. Round trip = capture to the viewer's ack: when it rises above the
/// lowest value of the last 10 s, a queue is building somewhere, so the bitrate drops; after 2 s of calm it climbs back.
/// "Calm" scales with that lowest round trip (jitter grows with the path).
public sealed class RateControl
{
    readonly int _target, _min;
    readonly LinkedList<(double T, double Rtt)> _window = new(); // increasing Rtt: First is the 10 s minimum
    double _avg = -1, _lastDecision = double.MinValue, _calmSince;

    public int Kbps { get; private set; }

    /// Smoothed round trip, ms.
    public double Rtt => Math.Max(0, _avg);

    public RateControl(int targetKbps)
    {
        _target = Kbps = targetKbps;
        _min = Math.Max(300, targetKbps / 10); // low enough to keep a 2 Mbit/s link without a queue at the 5 Mbit/s preset
    }

    /// One acknowledged frame (ms, same clock). Returns the new bitrate when it changes.
    public int? Sample(double rtt, double now)
    {
        while (_window.Count > 0 && _window.Last!.Value.Rtt >= rtt) _window.RemoveLast();
        _window.AddLast((now, rtt));
        while (_window.First!.Value.T < now - 10_000) _window.RemoveFirst();
        _avg = _avg < 0 ? rtt : _avg * 0.8 + rtt * 0.2;
        if (now - _lastDecision < 500) return null;
        _lastDecision = now;

        var floor = _window.First!.Value.Rtt;
        var queue = _avg - floor;
        // a long path jitters by a share of its round trip: on 4G through a relay (130 ms) a fixed 30 ms was never calm
        var calm = Math.Max(30, floor * 0.35);
        var next = Kbps;
        if (queue > Math.Max(80, calm * 2)) { next = Math.Max(_min, (int)(Kbps * 0.7)); _calmSince = now; }
        else if (queue > calm) _calmSince = now;
        else if (now - _calmSince >= 2000) next = Math.Min(_target, (int)(Kbps * 1.1) + 1);
        if (next == Kbps) return null;
        Kbps = next;
        return next;
    }
}
