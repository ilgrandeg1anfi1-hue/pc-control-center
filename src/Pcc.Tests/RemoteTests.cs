using Pcc.Remote;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

public class RemoteTests
{
    [Fact]
    public void Monochrome_cursor_becomes_rgba_with_transparency()
    {
        // 8x2 monochrome: AND rows then XOR rows (1 byte pitch). Pixel 0 transparent, 1 black, 2 white, 3 invert→black.
        var src = new byte[] { 0b1001_1111, 0xFF, 0b0011_0000, 0x00 };
        var shape = new OutduplPointerShapeInfo { Type = 1, Width = 8, Height = 4, Pitch = 1 };
        var msg = Pcc.Remote.Cursor.ToRgba(src, shape)!;
        Assert.Equal(2, msg[0]);
        Assert.Equal(9 + 8 * 2 * 4, msg.Length);
        byte[] Px(int i) => msg.AsSpan(9 + i * 4, 4).ToArray();
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Px(0));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Px(1));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, Px(2));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Px(3));
    }

    /// The light and the dark grey of a Windows window: without a declared range the driver wrote 0-255, which a browser reads as 16-235, and they came out white and almost black.
    [Theory]
    [InlineData(243, 243, 243, 225, 128, 128)]
    [InlineData(32, 32, 32, 43, 128, 128)]
    [InlineData(255, 0, 0, 63, 102, 240)]
    public void Colours_are_written_the_way_a_browser_reads_them(int r, int g, int b, int y, int u, int v)
    {
        const int size = 64;
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, null!, out ID3D11Device? device, out ID3D11DeviceContext? ctx).Failure) return; // no GPU, as on the build server
        using var _d = device!; using var _c = ctx!;
        using var vdev = device!.QueryInterfaceOrNull<ID3D11VideoDevice>();
        if (vdev is null) return;
        using var vctx = ctx!.QueryInterface<ID3D11VideoContext>();
        var content = new VideoProcessorContentDescription { InputWidth = size, InputHeight = size, OutputWidth = size, OutputHeight = size, InputFrameRate = new(30, 1), OutputFrameRate = new(30, 1), Usage = VideoUsage.PlaybackNormal };
        if (vdev.CreateVideoProcessorEnumerator(ref content, out var vpEnum).Failure) return;
        using var _e = vpEnum!;
        vdev.CreateVideoProcessor(vpEnum!, 0, out var vp).CheckError();
        using var _v = vp!;
        ID3D11Texture2D Texture(Format f, ResourceUsage usage, BindFlags bind, CpuAccessFlags cpu) => device.CreateTexture2D(new Texture2DDescription
            { Width = size, Height = size, MipLevels = 1, ArraySize = 1, Format = f, SampleDescription = new(1, 0), Usage = usage, BindFlags = bind, CPUAccessFlags = cpu });
        using var screen = Texture(Format.B8G8R8A8_UNorm, ResourceUsage.Default, BindFlags.RenderTarget, 0);
        using var nv12 = Texture(Format.NV12, ResourceUsage.Default, BindFlags.RenderTarget, 0);
        using var read = Texture(Format.NV12, ResourceUsage.Staging, 0, CpuAccessFlags.Read);
        using (var target = device.CreateRenderTargetView(screen)) ctx.ClearRenderTargetView(target, new Vortice.Mathematics.Color4(r / 255f, g / 255f, b / 255f, 1));
        vdev.CreateVideoProcessorInputView(screen, vpEnum!, new VideoProcessorInputViewDescription { ViewDimension = VideoProcessorInputViewDimension.Texture2D }, out var from).CheckError();
        vdev.CreateVideoProcessorOutputView(nv12, vpEnum!, new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D }, out var to).CheckError();
        using var _f = from!; using var _t = to!;
        Streamer.SetColours(vctx, vp!);
        vctx.VideoProcessorBlt(vp!, to!, 0, 1, [new VideoProcessorStream { Enable = true, InputSurface = from! }]);
        ctx.CopyResource(read, nv12);
        var map = ctx.Map(read, 0, MapMode.Read);
        var got = new byte[3];
        System.Runtime.InteropServices.Marshal.Copy(map.DataPointer + 8 * (nint)map.RowPitch + 8, got, 0, 1);
        System.Runtime.InteropServices.Marshal.Copy(map.DataPointer + (size + 4) * (nint)map.RowPitch + 8, got, 1, 2);
        ctx.Unmap(read, 0);
        Assert.InRange(got[0], y - 2, y + 2); Assert.InRange(got[1], u - 2, u + 2); Assert.InRange(got[2], v - 2, v + 2);
    }

    /// One frame of 400 KB and more when a page of text appears: the picture stood still for a second at 5 Mbit/s.
    [Fact]
    public void On_a_slow_link_a_new_page_is_a_small_frame()
    {
        const int w = 1920, h = 1080;
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, null!, out ID3D11Device? device, out ID3D11DeviceContext? ctx).Failure) return; // no GPU, as on the build server
        using var _d = device!; using var _c = ctx!;
        using (var mt = device!.QueryInterface<ID3D11Multithread>()) mt.SetMultithreadProtected(true);
        using var tex = device.CreateTexture2D(new Texture2DDescription { Width = w, Height = h, MipLevels = 1, ArraySize = 1, Format = Format.NV12, SampleDescription = new(1, 0), Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget });
        // like text: short strokes, black on white
        var rnd = new Random(1);
        var page = new byte[w * h * 3 / 2];
        Array.Fill(page, (byte)128);
        for (var i = 0; i < w * h; i += 6) page.AsSpan(i, 6).Fill(rnd.Next(4) == 0 ? (byte)16 : (byte)235);
        ctx!.UpdateSubresource<byte>(page, tex, 0, w, 0);
        int First(int page)
        {
            using var enc = new Encoder(device, w, h, 30, 5000, allowHardware: true, page);
            if (!enc.Async) return 0;
            var size = 0;
            while (size == 0) if (enc.WaitEvent()) enc.Input(tex); else enc.Output(b => size = b.Length);
            return size;
        }
        int large = First(0), small = First(125_000);
        Assert.True(large == 0 || small < large * 0.6, $"{large} -> {small}");
    }

    /// The page sends all its settings again to turn the sound on: rebuilding the stream for that froze the picture for a quarter of a second and started the bitrate over.
    [Fact]
    public void The_same_settings_again_leave_the_stream_alone()
    {
        int infos = 0, keys = 0;
        var cfg = new StreamConfig(640, 360, 30, 2000);
        using var s = new Streamer(cfg, m => { if (m[0] == 1 && m[1] == 1) Interlocked.Increment(ref keys); }, m => { if (m.ToString()!.Contains("t = info")) Interlocked.Increment(ref infos); },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        if (!SpinWait.SpinUntil(() => Volatile.Read(ref keys) > 0, 5000)) return; // no screen to capture, as on the build server
        s.Configure(cfg with { });
        Assert.Equal(2, Volatile.Read(ref infos)); // the page waits for it, at once
        Thread.Sleep(700);
        Assert.Equal((2, 1), (Volatile.Read(ref infos), Volatile.Read(ref keys)));
        s.Configure(cfg with { Fps = 20 });
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref keys) == 2, 5000));
    }

    /// A still screen sends nothing, and a page stayed as soft as its first frame until something moved. Where something moves all the time it proves nothing.
    [Fact]
    public void A_still_picture_is_sent_again_until_it_is_sharp()
    {
        var frames = 0;
        Streamer? s = null;
        using var _ = s = new Streamer(new StreamConfig(640, 360, 30, 2000), m => { if (m[0] == 1) { Interlocked.Increment(ref frames); Volatile.Read(ref s)?.Ack(BitConverter.ToDouble(m, 2)); } }, _ => { },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        if (!SpinWait.SpinUntil(() => Volatile.Read(ref frames) > 0, 5000)) return; // no screen to capture, as on the build server
        Thread.Sleep(900);
        Assert.InRange(Volatile.Read(ref frames), 6, 40);
    }

    // one 1920x1080 monitor; a second one on its left, on its right and lower; a portrait one above
    public static TheoryData<int[][]> Desks => new() { new int[][] { [0, 0, 1920, 1080] }, new int[][] { [0, 0, 1920, 1080], [-1280, 100, 1280, 1024] },
        new int[][] { [0, 0, 1920, 1080], [1920, 300, 2560, 1440] }, new int[][] { [0, 0, 1920, 1080], [400, -1920, 1080, 1920] } };

    [Theory, MemberData(nameof(Desks))]
    public void Second_screen_goes_where_it_was_put_touching_the_others_and_covering_none(int[][] desk)
    {
        var others = desk.Select(r => new System.Drawing.Rectangle(r[0], r[1], r[2], r[3])).ToList();
        foreach (var side in Display.Sides)
            foreach (var (w, h) in new[] { (1280, 720), (720, 1280), (2560, 1440), (1440, 2560) })
            {
                var me = new System.Drawing.Rectangle(Display.Beside(others, w, h, side), new(w, h));
                Assert.DoesNotContain(others, me.IntersectsWith);
                Assert.True(side switch { "left" => others.All(o => me.Right <= o.Left), "right" => others.All(o => me.Left >= o.Right), "above" => others.All(o => me.Bottom <= o.Top), _ => others.All(o => me.Top >= o.Bottom) }, side);
                var touching = me; touching.Inflate(1, 1);
                Assert.Contains(others, o => System.Drawing.Rectangle.Intersect(touching, o) is var x && Math.Max(x.Width, x.Height) > 100); // a long shared edge: the pointer crosses there
            }
    }

    [Fact]
    public void Key_map_covers_the_keyboard()
    {
        foreach (var code in new[] { "KeyA", "KeyZ", "Digit0", "Digit9", "F1", "F12", "Enter", "Escape", "ArrowLeft", "Delete", "MetaLeft", "ControlRight", "NumpadEnter" })
            Assert.True(Pcc.Remote.Keys.Map.ContainsKey(code), code);
        Assert.Equal((ushort)0x1E, Pcc.Remote.Keys.Map["KeyA"].Scan);
        Assert.Equal((ushort)0x44, Pcc.Remote.Keys.Map["F10"].Scan);
        Assert.True(Pcc.Remote.Keys.Map["ArrowUp"].Extended);
    }

    [Theory]
    [InlineData(ModeRotation.Identity)]
    [InlineData(ModeRotation.Rotate90)]
    [InlineData(ModeRotation.Rotate180)]
    [InlineData(ModeRotation.Rotate270)]
    public void Gdi_unrotate_is_exact_inverse_of_dxgi_rotation(ModeRotation rot)
    {
        // Upright 3x2 image with unique pixel values 1..6
        const int w = 3, h = 2;
        var upright = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) upright[i * 4] = (byte)(i + 1);
        var raw = new byte[w * h * 4];
        GdiCapture.UnrotateToRaw(upright, raw, w, h, rot);

        var sideways = rot is ModeRotation.Rotate90 or ModeRotation.Rotate270;
        int rawW = sideways ? h : w, rawH = sideways ? w : h;
        // Apply forward CW rotation (matching D3D11 VideoProcessorSetStreamRotation) and verify round-trip
        var back = new byte[w * h * 4];
        for (var ry = 0; ry < rawH; ry++)
            for (var rx = 0; rx < rawW; rx++)
            {
                var (ux, uy) = rot switch
                {
                    ModeRotation.Rotate90 => (rawH - 1 - ry, rx),
                    ModeRotation.Rotate180 => (rawW - 1 - rx, rawH - 1 - ry),
                    ModeRotation.Rotate270 => (ry, rawW - 1 - rx),
                    _ => (rx, ry),
                };
                raw.AsSpan((ry * rawW + rx) * 4, 4).CopyTo(back.AsSpan((uy * w + ux) * 4, 4));
            }
        Assert.Equal(upright, back);
    }
}

public class ClipboardTests
{
    [Theory]
    [InlineData("Text", 1, false)]
    [InlineData("CanIncludeInClipboardHistory", 1, false)]
    [InlineData("CanIncludeInClipboardHistory", 0, true)]
    [InlineData("CanUploadToCloudClipboard", 0, true)]
    [InlineData("ExcludeClipboardContentFromMonitorProcessing", 1, true)]
    [InlineData("Clipboard Viewer Ignore", 1, true)]
    public void What_a_password_manager_copies_stays_on_the_pc(string format, int value, bool stays) =>
        Assert.Equal(stays, Pcc.Remote.ClipboardSync.IsPrivate(f => f == format ? value : null));

    /// Read back by Windows itself, without touching the clipboard of who runs the tests.
    [Fact]
    public void Files_are_put_on_the_clipboard_as_explorer_does()
    {
        string[] paths = [@"C:\Users\x\Downloads\perché no.pdf", @"D:\foto 😀.jpg"];
        var data = Pcc.Files.FileClipboard.Pack(paths);
        var drop = System.Runtime.InteropServices.Marshal.AllocHGlobal(data.Length);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(data, 0, drop, data.Length);
            Assert.Equal(paths, Pcc.Files.FileClipboard.Unpack(drop));
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(drop); }
    }
}

public class AppsTests
{
    [Theory]
    [InlineData("https://discord.com/channels/123456789012/987654321098", "discord://-/channels/123456789012/987654321098")]
    [InlineData("https://ptb.discord.com/channels/@me/987654321098", "discord://-/channels/@me/987654321098")]
    [InlineData("https://discord.com/channels/123456789012", "discord://-/channels/123456789012")]
    [InlineData("https://evil.com/channels/1/2", null)]
    [InlineData("discord://-/channels/123456789012/1;calc", null)]
    public void Discord_links(string url, string? expected) => Assert.Equal(expected, Pcc.Apps.Discord.DeepLink(url));

    [Fact]
    public void Winget_table_parses_by_header_columns()
    {
        var o = "   - \r  | \r\nNome                              Id                              Versione                  Disponibile               Origine\n" +
                "-----------------------------------------------------------------------------------------------------------------------------\n" +
                "Malwarebytes version 5.7.3.376    Malwarebytes.Malwarebytes       5.7.3.376                 5.8.2.430                 winget\n" +
                "Spotify                           Spotify.Spotify                 1.3.11.2657.gab535a3f4acc 1.3.12.2781.g1dd5c2566d12 winget\n" +
                "2 aggiornamenti disponibili.\n";
        var list = Pcc.Apps.Winget.Parse(o);
        Assert.Equal(2, list.Count);
        Assert.Equal(new Pcc.Apps.Winget.Update("Spotify", "Spotify.Spotify", "1.3.11.2657.gab535a3f4acc", "1.3.12.2781.g1dd5c2566d12"), list[1]);
        Assert.Equal("Malwarebytes version 5.7.3.376", list[0].Name);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\App\unins000.exe"" /SILENT", @"C:\Program Files\App\unins000.exe", "/SILENT")]
    [InlineData(@"C:\Program Files\App\uninstall.exe --x", @"C:\Program Files\App\uninstall.exe", "--x")]
    [InlineData("MsiExec.exe /I{ABC}", "MsiExec.exe", "/I{ABC}")]
    public void Uninstall_command_split(string cmd, string exe, string args) => Assert.Equal((exe, args), Pcc.Apps.Installed.Split(cmd));

    [Fact]
    public void Bitrate_drops_when_acks_slow_down_and_recovers_after_calm()
    {
        var rc = new RateControl(5000);
        double t = 0;
        for (; t < 3000; t += 33) rc.Sample(40, t);            // steady 40 ms round trip
        Assert.Equal(5000, rc.Kbps);
        for (; t < 5000; t += 33) rc.Sample(400, t);           // queue building: well above the 40 ms floor
        Assert.True(rc.Kbps < 2500, $"dropped to {rc.Kbps}");
        Assert.True(rc.Kbps >= 500);                           // never below 10% of the target
        for (; t < 40000; t += 33) rc.Sample(40, t);           // calm again
        Assert.Equal(5000, rc.Kbps);
    }

    [Theory]
    [InlineData(130, 81)] // 4G through a relay
    public void Bitrate_recovers_on_a_jittery_link(int floor, int jitter)
    {
        // frames jitter by 0…jitter ms around a fixed floor, with no queue. The fixed 30 ms "calm" threshold was never met
        // there, so one congestion drop kept the picture blurred for the rest of the session
        var rc = new RateControl(5000);
        double t = 0; var i = 0;
        double Jitter() => floor + i++ * 37 % jitter;
        for (; t < 3000; t += 33) rc.Sample(Jitter(), t);
        for (; t < 5000; t += 33) rc.Sample(600, t);           // a real queue: the bitrate drops
        Assert.True(rc.Kbps < 2500, $"dropped to {rc.Kbps}");
        for (; t < 60000; t += 33) rc.Sample(Jitter(), t);
        Assert.Equal(5000, rc.Kbps);
    }

    [Fact]
    public void Opus_packer_resamples_and_emits_20ms_packets()
    {
        var packets = new List<byte[]>();
        var p = new OpusPacker(44100, packets.Add);
        var pcm = new short[44100 * 2]; // 1 s stereo 440 Hz
        for (var i = 0; i < 44100; i++) pcm[i * 2] = pcm[i * 2 + 1] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 44100));
        for (var o = 0; o < pcm.Length; o += 882) p.Push(pcm[o..Math.Min(pcm.Length, o + 882)]); // 10 ms chunks like WASAPI
        Assert.InRange(packets.Count, 48, 50);
        Assert.All(packets, m => Assert.Equal(6, m[0]));
        var dec = Concentus.OpusCodecFactory.CreateDecoder(48000, 2);
        var outPcm = new short[960 * 2];
        Assert.Equal(960, dec.Decode(packets[10].AsSpan(1), outPcm, 960));
        var bytes = packets.Sum(m => m.Length);
        Assert.InRange(bytes, 5_000, 16_000); // ~96 kbps instead of ~1.4 Mbps PCM
    }
}
