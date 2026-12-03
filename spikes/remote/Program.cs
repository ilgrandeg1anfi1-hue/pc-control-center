// Spike (throwaway): DXGI Desktop Duplication -> D3D11 video processor (BGRA->NV12, scale)
// -> Media Foundation hardware H.264 encoder (async MFT) -> WebSocket -> WebCodecs page.
// Usage: dotnet run -- [width] [height] [kbps]   then open http://localhost:8099/
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;

int outW = args.Length > 0 ? int.Parse(args[0]) : 1280;
int outH = args.Length > 1 ? int.Parse(args[1]) : 720;
int kbps = args.Length > 2 ? int.Parse(args[2]) : 4000;
const int Fps = 30;
// GUIDs from mfapi.h / codecapi.h (no Windows SDK here: failures are logged at runtime)
var H264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
var NV12 = new Guid("3231564E-0000-0010-8000-00AA00389B71");
var MftFriendlyName = new Guid("314ffbae-5b41-4c95-9c19-4e7d586face3");
var LowLatency = new Guid("9c27891a-ed7a-40e1-88e8-b22727a024ee");
var GopSize = new Guid("95f31b26-95a4-41aa-9303-246a7fc6eef1");
var ForceKeyFrame = new Guid("398c1b98-8353-475a-9ef2-8f265d260345");

// ---------- D3D11 + duplication ----------
D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
    [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
using (var mt = device!.QueryInterface<ID3D11Multithread>()) mt.SetMultithreadProtected(true);
using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
using var adapter = dxgiDevice.GetAdapter();
adapter.EnumOutputs(0, out IDXGIOutput? output).CheckError();
using var output1 = output!.QueryInterface<IDXGIOutput1>();
var dupl = output1.DuplicateOutput(device);
int srcW = (int)dupl.Description.ModeDescription.Width, srcH = (int)dupl.Description.ModeDescription.Height;
Console.WriteLine($"GPU: {adapter.Description.Description}  desktop {srcW}x{srcH} -> stream {outW}x{outH} @{Fps} {kbps} kbps");

// ---------- video processor BGRA -> NV12 ----------
var vdev = device.QueryInterface<ID3D11VideoDevice>();
var vctx = ctx!.QueryInterface<ID3D11VideoContext>();
var content = new VideoProcessorContentDescription {
    InputFrameFormat = VideoFrameFormat.Progressive, InputWidth = (uint)srcW, InputHeight = (uint)srcH,
    OutputWidth = (uint)outW, OutputHeight = (uint)outH, InputFrameRate = new Rational(Fps, 1), OutputFrameRate = new Rational(Fps, 1),
    Usage = VideoUsage.PlaybackNormal };
vdev.CreateVideoProcessorEnumerator(ref content, out var vpEnum).CheckError();
vdev.CreateVideoProcessor(vpEnum!, 0, out var vp).CheckError();
var bgra = device.CreateTexture2D(new Texture2DDescription {
    Width = (uint)srcW, Height = (uint)srcH, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
    SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget });
vdev.CreateVideoProcessorInputView(bgra, vpEnum!, new VideoProcessorInputViewDescription {
    ViewDimension = VideoProcessorInputViewDimension.Texture2D }, out var inView).CheckError();
// small ring so the async encoder can still hold a frame while we write the next one
var nv12 = new ID3D11Texture2D[3]; var outViews = new ID3D11VideoProcessorOutputView[3];
for (int i = 0; i < nv12.Length; i++) {
    nv12[i] = device.CreateTexture2D(new Texture2DDescription {
        Width = (uint)outW, Height = (uint)outH, MipLevels = 1, ArraySize = 1, Format = Format.NV12,
        SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget });
    vdev.CreateVideoProcessorOutputView(nv12[i], vpEnum!, new VideoProcessorOutputViewDescription {
        ViewDimension = VideoProcessorOutputViewDimension.Texture2D }, out outViews[i]!).CheckError();
}

// ---------- MF hardware H.264 encoder ----------
MediaFactory.MFStartup(false).CheckError();
var outInfo = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = H264 };
var acts = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)(EnumFlag.EnumFlagHardware | EnumFlag.EnumFlagSortandfilter), null, outInfo).ToList();
if (acts.Count == 0) throw new Exception("No hardware H.264 encoder MFT");
foreach (var a in acts) Console.WriteLine($"Encoder found: {a.GetAllocatedString(MftFriendlyName)}");
var enc = acts[0].ActivateObject<IMFTransform>();
enc.Attributes.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
var devMgr = MediaFactory.MFCreateDXGIDeviceManager();
devMgr.ResetDevice(device);
enc.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)(nint)devMgr.NativePointer);
var codec = (ICodecAPI)Marshal.GetObjectForIUnknown(enc.NativePointer);
void SetCodec(string name, Guid g, uint v) { object o = v; Console.WriteLine($"  {name}={v}: hr=0x{codec.SetValue(ref g, ref o):X8}"); }
SetCodec("LowLatency", LowLatency, 1);
SetCodec("GopSize", GopSize, (uint)(Fps * 4));

var ot = MediaFactory.MFCreateMediaType();
ot.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
ot.Set(MediaTypeAttributeKeys.Subtype, H264);
ot.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)(kbps * 1000));
ot.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)outW << 32) | (uint)outH);
ot.Set(MediaTypeAttributeKeys.FrameRate, ((ulong)Fps << 32) | 1u);
ot.Set(MediaTypeAttributeKeys.InterlaceMode, 2u); // progressive
ot.Set(new Guid("ad76a80b-2d5c-4e0b-b375-64e520137036"), 66u); // MF_MT_MPEG2_PROFILE = baseline (no B-frames)
enc.SetOutputType(0, ot, 0);
var it = MediaFactory.MFCreateMediaType();
it.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
it.Set(MediaTypeAttributeKeys.Subtype, NV12);
it.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)outW << 32) | (uint)outH);
it.Set(MediaTypeAttributeKeys.FrameRate, ((ulong)Fps << 32) | 1u);
it.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
enc.SetInputType(0, it, 0);
var events = enc.QueryInterface<IMFMediaEventGenerator>();
enc.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
enc.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);

// ---------- WebSocket / page server ----------
var clients = new List<WebSocket>();
var sw = Stopwatch.StartNew();
double NowMs() => sw.Elapsed.TotalMilliseconds;
// Kestrel on loopback only (http.sys rejects the *.ts.net Host header forwarded by tailscale serve)
string page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "index.html"));
var web = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
web.WebHost.UseUrls("http://127.0.0.1:8099");
web.Logging.ClearProviders();
var app = web.Build();
app.UseWebSockets();
app.Map("/ws", async (HttpContext hc) => {
    if (!hc.WebSockets.IsWebSocketRequest) { hc.Response.StatusCode = 400; return; }
    var ws = await hc.WebSockets.AcceptWebSocketAsync();
    lock (clients) clients.Add(ws);
    Flags.ForceKey = true;
    Console.WriteLine($"client connected: {hc.Request.Headers.UserAgent}");
    var buf = new byte[256];
    try {
        while (ws.State == WebSocketState.Open) {
            var r = await ws.ReceiveAsync(buf, default);
            if (r.MessageType == WebSocketMessageType.Close) break;
            // client acks each painted frame with the server capture timestamp
            if (double.TryParse(Encoding.UTF8.GetString(buf, 0, r.Count), CultureInfo.InvariantCulture, out var t)) Lat.Add(NowMs() - t);
        }
    } catch (WebSocketException) { }
    lock (clients) clients.Remove(ws);
});
app.MapGet("/", () => Results.Content(page, "text/html; charset=utf-8"));
_ = app.RunAsync();
Console.WriteLine("Open http://localhost:8099/");

// ---------- encode loop ----------
long frameNo = 0; int ring = 0; var capTimes = new Queue<double>(); long bytesSent = 0; var lastStat = NowMs(); int keyFrames = 0;
while (true) {
    using var ev = events.GetEvent(0);
    int type = (int)ev.EventType;
    if (type == 601) { // METransformNeedInput
        // wait for a new desktop frame up to one frame interval, else re-encode the last one
        var hr = dupl.AcquireNextFrame(1000 / Fps, out _, out var res);
        if (hr.Success) {
            using (res) using (var tex = res!.QueryInterface<ID3D11Texture2D>()) ctx.CopyResource(bgra, tex);
            dupl.ReleaseFrame();
        }
        vctx.VideoProcessorBlt(vp!, outViews[ring], 0, 1, [new VideoProcessorStream { Enable = true, InputSurface = inView! }]);
        if (Flags.ForceKey) { Flags.ForceKey = false; SetCodec("ForceKeyFrame", ForceKeyFrame, 1); }
        using var buf = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, nv12[ring], 0, false);
        using var sample = MediaFactory.MFCreateSample(); sample.AddBuffer(buf);
        sample.SampleTime = frameNo * 10_000_000 / Fps; sample.SampleDuration = 10_000_000 / Fps;
        capTimes.Enqueue(NowMs());
        enc.ProcessInput(0, sample, 0);
        ring = (ring + 1) % nv12.Length; frameNo++;
    } else if (type == 602) { // METransformHaveOutput
        var odb = new OutputDataBuffer { StreamID = 0 };
        enc.ProcessOutput(ProcessOutputFlags.None, 1, ref odb, out _);
        using var s = odb.Sample!; using var mb = s.ConvertToContiguousBuffer();
        mb.Lock(out IntPtr p, out _, out int len);
        var pkt = new byte[8 + len];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 8), capTimes.Count > 0 ? capTimes.Dequeue() : NowMs());
        Marshal.Copy(p, pkt, 8, len); mb.Unlock();
        if (Array.IndexOf(pkt, (byte)0x65, 8, Math.Min(len, 64)) >= 0) keyFrames++; // rough IDR count (NAL 0x65)
        bytesSent += len;
        WebSocket[] cs; lock (clients) cs = clients.ToArray();
        foreach (var c in cs) if (c.State == WebSocketState.Open) _ = c.SendAsync(pkt, WebSocketMessageType.Binary, true, default);
        if (NowMs() - lastStat > 2000) {
            Console.WriteLine($"frames {frameNo}  {bytesSent * 8 / (NowMs() - lastStat):F0} kbps  key {keyFrames}  clients {cs.Length}  {Lat.Summary()}");
            bytesSent = 0; lastStat = NowMs();
        }
    } else Console.WriteLine($"MF event {type} status {ev.Status}");
}

static class Flags { public static volatile bool ForceKey; }

static class Lat {
    static readonly List<double> v = new();
    public static void Add(double x) { lock (v) v.Add(x); }
    public static string Summary() {
        lock (v) {
            if (v.Count == 0) return "";
            v.Sort(); var s = $"capture->paint->ack ms p50 {v[v.Count / 2]:F0} p95 {v[(int)(v.Count * 0.95)]:F0} (n={v.Count})"; v.Clear(); return s;
        }
    }
}

[ComImport, Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICodecAPI {
    [PreserveSig] int IsSupported(ref Guid api);
    [PreserveSig] int IsModifiable(ref Guid api);
    [PreserveSig] int GetParameterRange(ref Guid api, out object min, out object max, out object step);
    [PreserveSig] int GetParameterValues(ref Guid api, out IntPtr values, out uint count);
    [PreserveSig] int GetDefaultValue(ref Guid api, out object value);
    [PreserveSig] int GetValue(ref Guid api, out object value);
    [PreserveSig] int SetValue(ref Guid api, ref object value);
}
