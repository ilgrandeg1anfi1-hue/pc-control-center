using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace Pcc.Remote;

/// Media Foundation H.264 encoder: hardware MFT (NVENC/AMF/QSV, async, reads GPU textures) or the Microsoft software MFT (sync, CPU copy).
sealed class Encoder : IDisposable
{
    static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71");
    static readonly Guid NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    static readonly Guid FriendlyName = new("314ffbae-5b41-4c95-9c19-4e7d586face3");
    static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    static readonly Guid ForceKeyFrame = new("398c1b98-8353-475a-9ef2-8f265d260345");
    static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    static readonly Guid BufferSize = new("0db96574-b6a4-4c8b-8106-3773de0310cd"); // CODECAPI_AVEncCommonBufferSize, bytes
    static readonly Guid Mpeg2Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    static readonly Guid QualityVsSpeed = new("98332df8-03cd-476b-89fa-3f9e442dec9f"); // CODECAPI_AVEncCommonQualityVsSpeed
    static readonly Guid DefaultBFrames = new("8d390aac-dc5c-4200-b57f-814d04babab2"); // CODECAPI_AVEncMPVDefaultBPictureCount
    const int NeedMoreInput = unchecked((int)0xC00D6D72);
    const int NoEvents = unchecked((int)0xC00D3E80); // MF_E_NO_EVENTS_AVAILABLE

    static int _started;
    readonly IMFActivateCollection _acts;
    readonly IMFActivate _act;
    readonly IMFTransform _mft;
    readonly ICodecAPI? _codec;
    readonly IMFMediaEventGenerator? _events;
    readonly IMFDXGIDeviceManager? _manager;
    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _ctx;
    readonly ID3D11Texture2D? _staging;
    readonly int _w, _h, _fps;
    readonly bool _providesSamples;
    readonly int _outSize;
    long _frame;

    public string Name { get; }
    public bool Async { get; }

    /// page: about the most bytes for one frame, 0 = no limit. Left alone NVENC spends a second of the bitrate, or more, on a page that changes.
    public Encoder(ID3D11Device device, int w, int h, int fps, int kbps, bool allowHardware, int page = 0)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) MediaFactory.MFStartup(false).CheckError();
        _device = device; _ctx = device.ImmediateContext; _w = w; _h = h; _fps = fps;
        var outInfo = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = H264 };
        // the collection owns the activation objects: kept until Dispose, where the chosen one is shut down first
        IMFActivateCollection? acts = allowHardware ? MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)(EnumFlag.EnumFlagHardware | EnumFlag.EnumFlagSortandfilter), null, outInfo) : null;
        Async = acts?.Any() == true;
        if (!Async)
        {
            acts?.Dispose();
            acts = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)(EnumFlag.EnumFlagSyncmft | EnumFlag.EnumFlagSortandfilter), null, outInfo);
        }
        _acts = acts!;
        var act = _acts.FirstOrDefault();
        if (act is null) { _acts.Dispose(); throw new InvalidOperationException("No H.264 encoder available"); }
        _act = act;
        Name = act.GetAllocatedString(FriendlyName) ?? (Async ? "H.264 hardware" : "H.264 software");
        try
        {
            _mft = act.ActivateObject<IMFTransform>(); // inside: a failed activation must still shut down the enumerated activation objects

            if (Async)
            {
                using (var attrs = _mft.Attributes) attrs.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
                _manager = MediaFactory.MFCreateDXGIDeviceManager();
                _manager.ResetDevice(device);
                _mft.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)(nint)_manager.NativePointer);
                _events = _mft.QueryInterface<IMFMediaEventGenerator>();
            }
            try { _codec = (ICodecAPI)Marshal.GetObjectForIUnknown(_mft.NativePointer); } catch { _codec = null; }
            try { using var attrs = _mft.Attributes; attrs.Set(LowLatency, 1u); } catch { } // MF_LOW_LATENCY (same GUID): honoured by encoders that ignore the ICodecAPI value
            SetCodec(LowLatency, 1u);
            SetCodec(DefaultBFrames, 0u); // explicit zero B-frames for minimum encode/decode reordering latency
            SetCodec(QualityVsSpeed, 0u); // favor lowest encoding latency over offline compression efficiency
            SetCodec(RateControlMode, 0u); // CBR: keeps the bitrate near the target (the spike ran ~2x over without it)
            SetCodec(MeanBitRate, (uint)(kbps * 1000));
            if (page > 0) SetCodec(BufferSize, (uint)page); // only here: once the encoder runs it is ignored
            // no periodic keyframes: the transport is reliable and the viewer asks for one when it needs it. Every 5 s a 1080p
            // keyframe (~110 KB, 8x a normal frame) was a burst that a 2 Mbit/s mobile link took ~0.5 s to drain
            SetCodec(GopSize, (uint)(fps * 600));

            using var ot = MediaFactory.MFCreateMediaType();
            ot.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            ot.Set(MediaTypeAttributeKeys.Subtype, H264);
            ot.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)(kbps * 1000));
            ot.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)w << 32) | (uint)h);
            ot.Set(MediaTypeAttributeKeys.FrameRate, ((ulong)fps << 32) | 1u);
            ot.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
            ot.Set(Mpeg2Profile, Async ? 66u : 77u); // baseline (no B-frames); the software MFT wants main, also without B-frames in low-latency mode
            _mft.SetOutputType(0, ot, 0);
            using var it = MediaFactory.MFCreateMediaType();
            it.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            it.Set(MediaTypeAttributeKeys.Subtype, NV12);
            it.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)w << 32) | (uint)h);
            it.Set(MediaTypeAttributeKeys.FrameRate, ((ulong)fps << 32) | 1u);
            it.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
            _mft.SetInputType(0, it, 0);

            if (!Async)
            {
                var si = _mft.GetOutputStreamInfo(0);
                _providesSamples = (si.Flags & 0x100 /* MFT_OUTPUT_STREAM_PROVIDES_SAMPLES */) != 0;
                _outSize = Math.Max(si.Size, w * h * 3 / 2);
                _staging = device.CreateTexture2D(new Texture2DDescription
                {
                    Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = Vortice.DXGI.Format.NV12,
                    SampleDescription = new(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
                });
            }
            _mft.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
            _mft.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
        }
        catch { Dispose(); throw; } // a half-built encoder must still give back its hardware session
    }

    void SetCodec(Guid g, uint v)
    {
        if (_codec is null) return;
        object o = v;
        _codec.SetValue(ref g, ref o); // best effort: unsupported settings are ignored by the encoder
    }

    public void RequestKeyFrame() => SetCodec(ForceKeyFrame, 1u);

    /// Changes the target bitrate while streaming (best effort: an encoder that ignores it keeps the old one).
    public void SetBitrate(int kbps) => SetCodec(MeanBitRate, (uint)(kbps * 1000));

    /// Async encoders: the next event. True = wants input, false = has output. Throws when the encoder reports an error or goes
    /// silent (a GPU reset, frequent on some drivers): the blocking GetEvent(0) then waited forever, the picture froze and the
    /// stream never rebuilt itself. The caller restarts the pipeline on a new device.
    /// shortcut: polls every 1 ms (adds ≤1 ms per frame); switch to BeginGetEvent with a wait handle if that ever shows in the latency.
    public bool WaitEvent(int timeoutMs = 2000)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var spinLimit = start + System.Diagnostics.Stopwatch.Frequency / 5000; // ~200 µs brief spin before yielding
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            IMFMediaEvent ev;
            try { ev = _events!.GetEvent(1); } // MF_EVENT_FLAG_NO_WAIT
            catch (SharpGenException e) when (e.ResultCode.Code == NoEvents)
            {
                if (Environment.TickCount64 > deadline) throw new TimeoutException($"{Name}: no response in {timeoutMs} ms");
                if (System.Diagnostics.Stopwatch.GetTimestamp() < spinLimit) Thread.SpinWait(64);
                else Thread.Sleep(1);
                continue;
            }
            using (ev)
                switch ((int)ev.EventType)
                {
                    case 601: return true;  // METransformNeedInput
                    case 602: return false; // METransformHaveOutput
                    case 1: throw new IOException($"{Name}: error 0x{ev.Status.Code:X8}"); // MEError: no more events will come
                }
        }
    }

    public void Input(ID3D11Texture2D nv12)
    {
        using var sample = MediaFactory.MFCreateSample();
        if (Async)
        {
            using var buf = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, nv12, 0, false);
            buf.CurrentLength = buf.MaxLength; // left at 0, some encoders take the sample for an empty one
            sample.AddBuffer(buf);
        }
        else
        {
            _ctx.CopyResource(_staging!, nv12);
            var map = _ctx.Map(_staging!, 0, MapMode.Read);
            try
            {
                using var buf = MediaFactory.MFCreateMemoryBuffer(_w * _h * 3 / 2);
                buf.Lock(out var dst, out _, out _);
                for (var y = 0; y < _h * 3 / 2; y++) // Y plane rows, then interleaved UV rows (same pitch)
                    unsafe { Buffer.MemoryCopy((void*)(map.DataPointer + y * (nint)map.RowPitch), (void*)(dst + y * _w), _w, _w); }
                buf.Unlock();
                buf.CurrentLength = _w * _h * 3 / 2;
                sample.AddBuffer(buf);
            }
            finally { _ctx.Unmap(_staging!, 0); }
        }
        sample.SampleTime = _frame * 10_000_000 / _fps;
        sample.SampleDuration = 10_000_000 / _fps;
        _frame++;
        _mft.ProcessInput(0, sample, 0);
    }

    /// Collects encoded output (Annex-B). Async: one packet per HaveOutput event; sync: drains everything ready.
    public void Output(Action<byte[]> packet)
    {
        while (true)
        {
            IMFSample? own = null;
            if (!Async && !_providesSamples)
            {
                own = MediaFactory.MFCreateSample();
                using var mem = MediaFactory.MFCreateMemoryBuffer(_outSize);
                own.AddBuffer(mem);
            }
            var odb = new OutputDataBuffer { StreamID = 0, Sample = own };
            var hr = _mft.ProcessOutput(ProcessOutputFlags.None, 1, ref odb, out _); // returns the HRESULT instead of throwing
            if (hr.Code == NeedMoreInput) { own?.Dispose(); odb.Events?.Dispose(); return; }
            if (hr.Failure) { (odb.Sample ?? own)?.Dispose(); odb.Events?.Dispose(); hr.CheckError(); }
            try
            {
                using (var s = odb.Sample!)
                using (var mb = s.ConvertToContiguousBuffer())
                {
                    mb.Lock(out var p, out _, out var len);
                    var bytes = new byte[len];
                    Marshal.Copy(p, bytes, 0, len);
                    mb.Unlock();
                    packet(bytes);
                }
            }
            finally { odb.Events?.Dispose(); }
            if (Async) return;
        }
    }

    public void Dispose()
    {
        try { _mft.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0); } catch { }
        _events?.Dispose();
        if (_codec is not null) Marshal.ReleaseComObject(_codec);
        _mft?.Dispose();
        // a hardware MFT keeps its NVENC/AMF session until its activation object is shut down: without this every
        // reconnection leaked one, and after ~11 the hardware encoder refused to start until the service restarted
        try { _act.ShutdownObject(); } catch { }
        _acts.Dispose();
        _manager?.Dispose();
        _staging?.Dispose();
    }
}

[ComImport, Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICodecAPI
{
    [PreserveSig] int IsSupported(ref Guid api);
    [PreserveSig] int IsModifiable(ref Guid api);
    [PreserveSig] int GetParameterRange(ref Guid api, out object min, out object max, out object step);
    [PreserveSig] int GetParameterValues(ref Guid api, out IntPtr values, out uint count);
    [PreserveSig] int GetDefaultValue(ref Guid api, out object value);
    [PreserveSig] int GetValue(ref Guid api, out object value);
    [PreserveSig] int SetValue(ref Guid api, ref object value);
}
