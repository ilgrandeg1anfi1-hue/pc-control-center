using System.Collections.Concurrent;
using Pcc.Remote;
using SharpGen.Runtime;

namespace Pcc.Devices;

/// The phone's camera on the PC: pcc-link receives it over WebRTC (H.264), here it is decoded and shown by the virtual camera.
public sealed class PhoneCamera : IDisposable
{
    const int MaxWaiting = 15; // half a second of pictures

    readonly VirtualCamera _cam;
    readonly ILogger _log;
    readonly BlockingCollection<byte[]> _queue = new(MaxWaiting);
    readonly Thread _thread;
    readonly Lock _gate = new();
    Link? _link;
    bool _disposed;
    volatile bool _needKey = true; // until a keyframe comes, pictures cannot be decoded
    int _frames, _quiet;
    long _bytes;
    volatile string _size = "";

    public PhoneCamera(VirtualCamera cam, ILogger log)
    {
        (_cam, _log) = (cam, log);
        _thread = new Thread(Run) { IsBackground = true, Name = "phone camera" };
        _thread.Start();
    }

    /// Answer to the phone's WebRTC offer; each one starts over (the first time, or after the network changed).
    public Task<string> Offer(string sdp, CancellationToken ct)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_link is { Closed: true }) { _link.Dispose(); _link = null; }
            if (_link is null)
            {
                _link = Link.Start(_log, (_, _) => { }, _ => { }) ?? throw new InvalidOperationException("pcc-link is not installed on the PC");
                _link.Media = Media;
            }
            _needKey = true;
            return _link.Offer(sdp, ct);
        }
    }

    /// Since the last call: pictures decoded and kbit received. After 3 silent calls (one a second) programs no longer see a frozen face.
    public (int Frames, long Kbit, string Size) Report()
    {
        var n = Interlocked.Exchange(ref _frames, 0);
        _quiet = n > 0 ? 0 : _quiet + 1;
        if (_quiet == 3) _cam.Show(null);
        return (n, Interlocked.Exchange(ref _bytes, 0) / 125, _size);
    }

    // link's reader thread: never waits
    void Media(bool key, byte[] annexB)
    {
        Interlocked.Add(ref _bytes, annexB.Length);
        if (key) _needKey = false;
        if (_needKey) return;
        try
        {
            if (_queue.TryAdd(annexB)) return;
            _needKey = true; // the PC is too busy: from the next keyframe, instead of running late
            var link = _link;
            link?.Keyframe();
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or IOException) { } // disposed
    }

    void Run()
    {
        H264Decoder? decoder = null;
        try
        {
            foreach (var picture in _queue.GetConsumingEnumerable())
                try
                {
                    decoder ??= new H264Decoder();
                    decoder.Decode(picture, Show);
                }
                catch (Exception e)
                {
                    _log.LogWarning(e, "phone camera");
                    decoder?.Dispose();
                    decoder = null;
                    _needKey = true;
                    try { _link?.Keyframe(); } catch (ObjectDisposedException) { }
                }
        }
        finally { decoder?.Dispose(); }
    }

    void Show(nint nv12, int stride, int rows, int w, int h)
    {
        _size = $"{w}×{h}";
        Interlocked.Increment(ref _frames);
        if (_cam.Viewers == 0) return; // nobody looks
        var next = _cam.Next();
        Nv12.Fit(nv12, stride, rows, w, h, next, VirtualCamera.W, VirtualCamera.H);
        _cam.Show(next);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _link?.Dispose(); // its UDP port goes with it
        }
        _queue.CompleteAdding();
        if (_thread.Join(2000)) _queue.Dispose();
        _cam.Show(null);
    }
}
