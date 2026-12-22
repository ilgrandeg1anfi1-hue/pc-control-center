using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Pcc.Core;

namespace Pcc.Remote;

/// The WebRTC sidecar `pcc-link.exe`: one per stream session, framed IPC on its stdin/stdout (docs/internal/LINK-SPEC.md).
public sealed class Link : IDisposable
{
    public static class Kind { public const byte Offer = 1, Answer = 2, Bin = 3, State = 4, Close = 5, Error = 6, Text = 7, Media = 8, Keyframe = 9; }
    public const int MaxFrame = 4 << 20, MaxQueued = 8 << 20;

    readonly Process _process;
    readonly Stream _in, _out;
    readonly ILogger _log;
    readonly Action<byte, byte[]> _text;
    readonly Action<string> _state;
    readonly Channel<byte[]> _queue = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    readonly Thread _reader;
    int _queued; // bytes waiting for the writer thread
    TaskCompletionSource<string>? _answer;
    volatile bool _closed;

    /// A picture of the browser's camera (keyframe or not, H.264 Annex-B), on the reader thread: it must not wait.
    public Action<bool, byte[]>? Media;
    /// A binary DataChannel frame (v1.5 binary input protocol) on chan 0 (reliable) or 1 (unreliable).
    public Action<byte, byte[]>? Bin;
    /// Signals that the WebRTC sidecar dropped a video delta frame due to backpressure.
    public Action? VideoKeyframeRequested;

    /// The process ended or its output broke: start a new one for the next offer.
    public bool Closed => _closed;

    internal Link(Process process, Stream stdin, Stream stdout, Stream stderr, ILogger log, Action<byte, byte[]> text, Action<string> state)
    {
        (_process, _in, _out, _log, _text, _state) = (process, stdin, stdout, log, text, state);
        new Thread(() =>
        {
            using var r = new StreamReader(stderr);
            try { while (r.ReadLine() is { } line) log.LogInformation("link: {line}", line); } catch (IOException) { }
        }) { IsBackground = true, Name = "pcc-link-log" }.Start();
        new Thread(Write) { IsBackground = true, Name = "pcc-link-write" }.Start();
        _reader = new Thread(Read) { IsBackground = true, Name = "pcc-link" };
        _reader.Start();
    }

    /// Null when the exe is not installed; throws when it cannot start. Either way the session stays on the WebSocket.
    /// text(chan, json) and state("connected" | "disconnected" | "failed" | "closed") run on the reader thread; "closed" also when the process ends.
    public static Link? Start(ILogger log, Action<byte, byte[]> text, Action<string> state)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "pcc-link.exe");
        if (!File.Exists(exe)) return null;
        var args = Environment.GetEnvironmentVariable("PCC_LINK_LOOPBACK") == "1" ? " --allow-loopback" : "";
        // measurements only (tests/ui/rtc.mjs): simulated loss and delay on the sidecar's UDP socket
        if (Environment.GetEnvironmentVariable("PCC_LINK_IMPAIR") is { Length: > 0 } impair && impair.All(c => char.IsAsciiLetterOrDigit(c) || c is '=' or ','))
            args += " --impair " + impair;
        var stdin = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var stdout = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        var stderr = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        try
        {
            var proc = Native.StartUnprivileged($"\"{exe}\"{args}", stdin.ClientSafePipeHandle.DangerousGetHandle(),
                stdout.ClientSafePipeHandle.DangerousGetHandle(), stderr.ClientSafePipeHandle.DangerousGetHandle());
            // our copies of the child ends must go, or stdout never reports EOF when the process exits
            stdin.DisposeLocalCopyOfClientHandle(); stdout.DisposeLocalCopyOfClientHandle(); stderr.DisposeLocalCopyOfClientHandle();
            return new Link(proc, stdin, stdout, stderr, log, text, state);
        }
        catch { stdin.Dispose(); stdout.Dispose(); stderr.Dispose(); throw; }
    }

    /// Sends the browser's offer; returns the answer, or throws with the sidecar's error text.
    public async Task<string> Offer(string sdp, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _answer, tcs)?.TrySetCanceled(); // a newer offer replaces the peer
        try
        {
            if (_closed) throw new IOException("pcc-link closed");
            if (!Post(Kind.Offer, 0, Encoding.UTF8.GetBytes(sdp))) throw new IOException("pcc-link closed");
            return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        finally { Interlocked.CompareExchange(ref _answer, null, tcs); }
    }

    public void Send(byte chan, ReadOnlySpan<byte> data, bool text) => Post(text ? Kind.Text : Kind.Bin, chan, data);

    /// Asks the browser's camera for a picture that does not need the ones before.
    public void Keyframe() => Post(Kind.Keyframe, 0, []);

    /// Closes the peer: its "closed" state arrives once the sidecar has done it.
    public void Close() => Post(Kind.Close, 0, []);

    /// Never blocks: the capture thread and the WebSocket loop call this, and a hung sidecar must not stop them.
    bool Post(byte kind, byte chan, ReadOnlySpan<byte> payload)
    {
        if (_closed || payload.Length > MaxFrame - 2) return false;
        var frame = Frame(kind, chan, payload);
        // acks keep at most a few frames on the way, so this much waiting means the sidecar no longer reads: ending it brings the WebSocket back
        if (Interlocked.Add(ref _queued, frame.Length) > MaxQueued) { Kill(); return false; }
        return _queue.Writer.TryWrite(frame);
    }

    void Kill() { try { _process.Kill(); } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or System.ComponentModel.Win32Exception) { } } // already gone

    void Write()
    {
        // this thread owns _in: closing it (the sidecar's signal to exit) from another one could block behind a write in progress
        try
        {
            using var _ = _in;
            while (_queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                while (_queue.Reader.TryRead(out var frame))
                {
                    _in.Write(frame); _in.Flush();
                    Interlocked.Add(ref _queued, -frame.Length);
                }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { } // the reader reports the exit
    }

    public static byte[] Frame(byte kind, byte chan, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxFrame - 2) throw new ArgumentException("frame too large");
        var f = new byte[6 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(f, (uint)(2 + payload.Length));
        f[4] = kind; f[5] = chan;
        payload.CopyTo(f.AsSpan(6));
        return f;
    }

    /// Null at a clean end of stream; throws on a truncated or oversized frame.
    public static (byte Kind, byte Chan, byte[] Payload)? ReadFrame(Stream s)
    {
        var head = new byte[6];
        var n = s.ReadAtLeast(head.AsSpan(0, 4), 4, throwOnEndOfStream: false);
        if (n == 0) return null;
        if (n < 4) throw new EndOfStreamException();
        var len = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (len is < 2 or > MaxFrame) throw new InvalidDataException($"frame length {len}");
        s.ReadExactly(head.AsSpan(4, 2));
        var payload = new byte[len - 2];
        s.ReadExactly(payload);
        return (head[4], head[5], payload);
    }

    void Read()
    {
        try
        {
            while (ReadFrame(_out) is { } f)
                switch (f.Kind)
                {
                    case Kind.Answer: Volatile.Read(ref _answer)?.TrySetResult(Encoding.UTF8.GetString(f.Payload)); break;
                    case Kind.Error:
                        var error = Encoding.UTF8.GetString(f.Payload);
                        if (Volatile.Read(ref _answer)?.TrySetException(new InvalidOperationException(error)) != true) _log.LogWarning("pcc-link: {error}", error);
                        break;
                    case Kind.Text: _text(f.Chan, f.Payload); break;
                    case Kind.Bin: Bin?.Invoke(f.Chan, f.Payload); break;
                    case Kind.Media: Media?.Invoke(f.Chan == 1, f.Payload); break;
                    case Kind.Keyframe: VideoKeyframeRequested?.Invoke(); break;
                    case Kind.State:
                        using (var doc = JsonDocument.Parse(f.Payload)) _state(doc.RootElement.GetProperty("state").GetString() ?? "");
                        break;
                }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException) { }
        catch (Exception e) { _log.LogWarning(e, "pcc-link reader"); }
        finally
        {
            _closed = true;
            Volatile.Read(ref _answer)?.TrySetException(new IOException("pcc-link closed"));
            try { _state("closed"); } catch { }
        }
    }

    public void Dispose()
    {
        _closed = true;
        _queue.Writer.TryComplete(); // the writer closes stdin: the sidecar closes the peer and exits; a hung one is killed
        try { if (!_process.WaitForExit(1000)) _process.Kill(); } catch { }
        if (Thread.CurrentThread != _reader) _reader.Join(1000);
        _out.Dispose();
        _process.Dispose();
    }
}
