using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc.Core;
using Pcc.Remote;

public class LinkTests
{
    [Fact]
    public void Frames_roundtrip_and_end_cleanly()
    {
        var ms = new MemoryStream();
        ms.Write(Link.Frame(Link.Kind.Text, 1, "{\"t\":\"m\"}"u8));
        ms.Write(Link.Frame(Link.Kind.Bin, 2, new byte[100_000]));
        ms.Write(Link.Frame(Link.Kind.Close, 0, []));
        ms.Position = 0;
        var a = Link.ReadFrame(ms)!.Value;
        Assert.Equal((Link.Kind.Text, (byte)1, "{\"t\":\"m\"}"), (a.Kind, a.Chan, Encoding.UTF8.GetString(a.Payload)));
        Assert.Equal(100_000, Link.ReadFrame(ms)!.Value.Payload.Length);
        Assert.Empty(Link.ReadFrame(ms)!.Value.Payload);
        Assert.Null(Link.ReadFrame(ms));
    }

    [Fact]
    public void Header_is_length_kind_channel()
    {
        Assert.Equal(new byte[] { 5, 0, 0, 0, 7, 3, 1, 2, 3 }, Link.Frame(7, 3, [1, 2, 3]));
    }

    [Fact]
    public void Oversized_or_truncated_frames_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Link.Frame(3, 0, new byte[Link.MaxFrame - 1]));
        Assert.Throws<InvalidDataException>(() => Link.ReadFrame(new MemoryStream([0, 0, 0x50, 0, 3, 0]))); // 5 MiB
        Assert.Throws<InvalidDataException>(() => Link.ReadFrame(new MemoryStream([1, 0, 0, 0, 3]))); // shorter than kind + chan
        Assert.Throws<EndOfStreamException>(() => Link.ReadFrame(new MemoryStream([10, 0, 0, 0, 7, 0, 1]))); // payload cut
        Assert.Throws<EndOfStreamException>(() => Link.ReadFrame(new MemoryStream([10, 0]))); // header cut
    }

    [Theory]
    [InlineData("{\"t\":\"net\",\"rtt\":3}", (byte)0)]
    [InlineData("{\"t\":\"pong\",\"ts\":1}", (byte)0)]
    [InlineData("{\"t\":\"clip\",\"s\":\"x\"}", null)]
    [InlineData("{\"t\":\"rtc-answer\",\"sdp\":\"\"}", null)]
    [InlineData("{\"t\":\"kicked\"}", null)]
    public void Text_routing(string json, byte? chan) => Assert.Equal(chan, RemoteApi.Route(Encoding.UTF8.GetBytes(json), true));

    [Theory]
    [InlineData(1, (byte)2)] // video
    [InlineData(2, (byte)0)] // cursor shape: reliable
    [InlineData(3, (byte)1)] // cursor position: lossy
    [InlineData(4, (byte)3)]
    [InlineData(6, (byte)3)]
    [InlineData(9, null)]
    public void Binary_routing(byte type, byte? chan) => Assert.Equal(chan, RemoteApi.Route([type, 0, 0], false));

    [Fact]
    public void A_pointer_too_big_for_one_message_stays_on_the_websocket() =>
        Assert.Null(RemoteApi.Route([2, .. new byte[256 * 256 * 4 + 8]], false));

    [Fact]
    public void A_hung_sidecar_neither_blocks_the_sender_nor_keeps_the_link()
    {
        using var closed = new ManualResetEventSlim();
        var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -Command Start-Sleep 60") // never reads its stdin
        { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
        using var link = new Link(p, p.StandardInput.BaseStream, p.StandardOutput.BaseStream, p.StandardError.BaseStream, NullLogger.Instance,
            (_, _) => { }, s => { if (s == "closed") closed.Set(); });
        var t = Stopwatch.StartNew();
        var chunk = new byte[64 * 1024];
        for (var sent = 0; sent <= Link.MaxQueued + 1_000_000; sent += chunk.Length) link.Send(2, chunk, false);
        Assert.True(t.ElapsedMilliseconds < 2000, $"blocked for {t.ElapsedMilliseconds} ms");
        Assert.True(closed.Wait(5000), "link still open");
    }

    [Fact]
    public void The_sidecar_runs_without_privileges()
    {
        using var stdin = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        using var stdout = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var stderr = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var p = Native.StartUnprivileged("whoami.exe /priv /fo csv /nh", stdin.ClientSafePipeHandle.DangerousGetHandle(),
            stdout.ClientSafePipeHandle.DangerousGetHandle(), stderr.ClientSafePipeHandle.DangerousGetHandle());
        stdin.DisposeLocalCopyOfClientHandle(); stdout.DisposeLocalCopyOfClientHandle(); stderr.DisposeLocalCopyOfClientHandle();
        var privileges = new StreamReader(stdout).ReadToEnd();
        Assert.Contains("SeChangeNotifyPrivilege", privileges);
        Assert.Single(privileges.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public void Late_moves_are_dropped()
    {
        var last = double.NegativeInfinity;
        Assert.False(RemoteApi.Stale(0, ref last));
        Assert.False(RemoteApi.Stale(2, ref last));
        Assert.True(RemoteApi.Stale(1, ref last));
        Assert.True(RemoteApi.Stale(2, ref last));
        Assert.False(RemoteApi.Stale(3, ref last));
    }
}
