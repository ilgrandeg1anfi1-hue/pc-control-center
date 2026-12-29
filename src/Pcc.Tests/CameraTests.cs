using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc.Devices;
using Vortice.MediaFoundation;

namespace Pcc.Tests;

/// The phone as a webcam: H.264 → NV12 → the virtual camera.
[Collection("alone")] // it counts milliseconds: with the other tests beside it, a picture took a second to arrive
public unsafe class CameraTests
{
    // 3 green pictures each, 640x360 and 270x480 (ffmpeg, x264 baseline)
    const string Wide = "AAAAAWdCwB7ZAKAv+XARAAADAAEAAAMAPA8WLkgAAAABaMuDyyAAAAFliIQL8RigACILHAAEXWOAAI8snJycnJycnJycnJycnJycnJycnJycnJycnJycnJycnJycnJycnJyddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddeAAAAAUGaOBXgDmYAAAABQZpUBPgDmYA=", Tall = "AAAAAWdCwBXZARD3rwEQAAADABAAAAMDwPFi5IAAAAABaMuDyyAAAAFliIQL8RigACILHAAEXWOAAI8snJycnJycnJycnJycnJycnXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXgAAAABQZo4FeAf+AAAAAFBmlQE+Af+";

    /// Annex-B → pictures: the parameter sets go with the slice after them.
    static List<byte[]> Pictures(string base64)
    {
        var b = Convert.FromBase64String(base64);
        List<int> starts = [];
        for (var i = 0; i + 4 < b.Length; i++) if (b[i] == 0 && b[i + 1] == 0 && b[i + 2] == 1) starts.Add(i > 0 && b[i - 1] == 0 ? i - 1 : i);
        List<byte[]> all = [];
        var from = 0;
        for (var k = 0; k < starts.Count; k++)
        {
            var nal = starts[k] + (b[starts[k] + 2] == 1 ? 3 : 4);
            if ((b[nal] & 0x1f) is not (1 or 5)) continue;
            var end = k + 1 < starts.Count ? starts[k + 1] : b.Length;
            all.Add(b[from..end]);
            from = end;
        }
        return all;
    }

    [Fact]
    public void Decodes_each_picture_at_once_and_follows_a_new_size()
    {
        using var d = new H264Decoder();
        List<(int W, int H, byte Y, byte U)> seen = [];
        foreach (var p in Pictures(Wide).Concat(Pictures(Tall)))
            d.Decode(p, (nv12, stride, rows, w, h) => seen.Add((w, h, ((byte*)nv12)[stride * (h - 1) + w - 1], ((byte*)nv12)[stride * rows])));
        Assert.Equal([(640, 360), (640, 360), (640, 360), (270, 480), (270, 480), (270, 480)], seen.Select(s => (s.W, s.H)));
        Assert.All(seen, s => { Assert.InRange(s.Y, 90, 130); Assert.InRange(s.U, 50, 100); }); // green
    }

    [Fact]
    public void Garbage_does_not_come_out_as_pictures()
    {
        using var d = new H264Decoder();
        var n = 0;
        try { d.Decode([0, 0, 0, 1, 0x65, 1, 2, 3, 4, 5, 6, 7], (_, _, _, _, _) => n++); } catch (SharpGen.Runtime.SharpGenException) { }
        Assert.Equal(0, n);
    }

    [Theory]
    [InlineData(1280, 720, 0, 0)] // as it is
    [InlineData(640, 360, 0, 0)] // enlarged
    [InlineData(720, 1280, 437, 0)] // upright: a band in the middle
    [InlineData(640, 480, 160, 0)]
    [InlineData(1280, 544, 0, 88)]
    public void Fits_the_whole_picture_without_stretching(int w, int h, int left, int top)
    {
        const int W = 1280, H = 720;
        int stride = (w + 15) / 16 * 16, rows = (h + 15) / 16 * 16;
        var src = new byte[stride * rows * 3 / 2];
        src.AsSpan().Fill(255); // the padding must never show
        for (var y = 0; y < h; y++) src.AsSpan(y * stride, w).Fill(100);
        for (var y = 0; y < h / 2; y++) for (var x = 0; x < w / 2; x++) (src[stride * rows + y * stride + x * 2], src[stride * rows + y * stride + x * 2 + 1]) = (60, 190);
        var dst = new byte[W * H * 3 / 2];
        fixed (byte* s = src) Nv12.Fit((nint)s, stride, rows, w, h, dst, W, H);

        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var inside = x >= left - 2 && x < W - left + 2 && y >= top - 2 && y < H - top + 2;
                var edge = left > 0 && (Math.Abs(x - left) <= 3 || Math.Abs(x - (W - left)) <= 3) || top > 0 && (Math.Abs(y - top) <= 3 || Math.Abs(y - (H - top)) <= 3);
                if (!edge) Assert.Equal(inside ? 100 : 16, dst[y * W + x]);
            }
        var c = W * H + H / 4 * W + W / 2; // the middle
        Assert.Equal((60, 190), (dst[c], dst[c + 1]));
        Assert.All(dst, b => Assert.NotEqual(255, b));
    }

    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint reserved, uint apartment);

    /// The camera Windows loads (src/cam/pcc-cam.dll, when it was built), read like a program does.
    [Fact]
    public void Programs_see_the_waiting_picture_then_the_phone()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "cam", VirtualCamera.Dll))) dir = Path.GetDirectoryName(dir.TrimEnd('\\'));
        if (dir is null || Directory.GetFiles(@"\\.\pipe\").Any(f => f.EndsWith("pcc-camera"))) return; // not built, or the installed one is running

        _ = CoInitializeEx(0, 0);
        MediaFactory.MFStartup(false).CheckError();
        using var cam = new VirtualCamera(NullLogger<VirtualCamera>.Instance);
        cam.StartAsync(default).Wait();

        var dll = NativeLibrary.Load(Path.Combine(dir, "src", "cam", VirtualCamera.Dll));
        var get = (delegate* unmanaged<Guid*, Guid*, nint*, int>)NativeLibrary.GetExport(dll, "DllGetClassObject");
        var canUnload = (delegate* unmanaged<int>)NativeLibrary.GetExport(dll, "DllCanUnloadNow");
        Guid clsid = new(VirtualCamera.Clsid), factoryId = new("00000001-0000-0000-C000-000000000046"), activateId = new("7FEE9E9A-4A89-47a6-899C-B6A53A70FB67");
        nint factory, raw;
        Assert.Equal(0, get(&clsid, &factoryId, &factory));
        Assert.Equal(0, ((delegate* unmanaged<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[3])(factory, 0, &activateId, &raw));

        using (var act = new IMFActivate(raw))
        {
            for (var round = 0; round < 2; round++) // opened, closed, opened again
            {
                using var source = act.ActivateObject<IMFMediaSource>();
                using (var reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, null))
                {
                    byte Corner()
                    {
                        using var s = reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out _);
                        Assert.Equal(SourceReaderFlag.None, flags);
                        Assert.NotNull(s);
                        using var b = s.ConvertToContiguousBuffer();
                        b.Lock(out var p, out _, out var len);
                        try { Assert.Equal(VirtualCamera.Size, (int)len); return *(byte*)p; } finally { b.Unlock(); }
                    }
                    long Until(byte want)
                    {
                        var t = Stopwatch.StartNew();
                        while (Corner() != want) Assert.True(t.ElapsedMilliseconds < 4000, $"never {want}");
                        return t.ElapsedMilliseconds;
                    }
                    Until(36); // the waiting picture's grey
                    Assert.True(SpinWait.SpinUntil(() => cam.Viewers == 1, 10_000), "nobody on the pipe"); // the camera draws the same grey by itself until it connects
                    var phone = cam.Next();
                    phone.AsSpan().Fill(200);
                    cam.Show(phone);
                    Assert.InRange(Until(200), 0, 200);
                    var fps = Stopwatch.StartNew();
                    for (var i = 0; i < 25; i++) Corner();
                    Assert.InRange(fps.ElapsedMilliseconds, 700, 1500); // repeats the last one at about 25 a second, no faster
                    cam.Show(null);
                    Until(36);
                }
                act.ShutdownObject();
            }
        }
        Assert.True(SpinWait.SpinUntil(() => cam.Viewers == 0, 3000), "the pipe is still open");
        Marshal.Release(factory);
        Assert.True(SpinWait.SpinUntil(() => canUnload() == 0, 2000), "objects left behind");
        cam.StopAsync(default).Wait();
    }
}
