using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace Pcc.Devices;

/// H.264 pictures → NV12, with the decoder that comes with Windows (software: a 720p camera costs a few % of one core).
public sealed class H264Decoder : IDisposable
{
    static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71");
    static readonly Guid NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    const int NeedMoreInput = unchecked((int)0xC00D6D72), StreamChange = unchecked((int)0xC00D6D61);

    static readonly Lazy<bool> Started = new(() => { MediaFactory.MFStartup(false).CheckError(); return true; });

    readonly IMFActivateCollection _acts; // owns the activation object: kept until Dispose
    readonly IMFActivate _act;
    readonly IMFTransform _mft;
    int _stride, _rows, _w, _h, _outSize;
    long _count;

    /// nv12: rows of `stride` bytes, the colour plane after `rows` of them; the picture is the top left w × h.
    public delegate void Picture(nint nv12, int stride, int rows, int w, int h);

    public H264Decoder()
    {
        _ = Started.Value;
        _acts = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoDecoder, (uint)(EnumFlag.EnumFlagSyncmft | EnumFlag.EnumFlagSortandfilter),
            new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = H264 }, null);
        var act = _acts.FirstOrDefault();
        if (act is null) { _acts.Dispose(); throw new InvalidOperationException("Windows has no H.264 decoder (N edition: install the Media Feature Pack)"); }
        _act = act;
        try
        {
            _mft = act.ActivateObject<IMFTransform>();
            _mft.Attributes.Set(LowLatency, 1u); // each picture comes out at once, not after a few more went in
            using var type = MediaFactory.MFCreateMediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            type.Set(MediaTypeAttributeKeys.Subtype, H264);
            type.Set(MediaTypeAttributeKeys.FrameSize, (1280ul << 32) | 720);
            type.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
            _mft.SetInputType(0, type, 0);
            ChooseOutput();
            _mft.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
            _mft.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
        }
        catch { Dispose(); throw; }
    }

    /// NV12, also when the size changes: the phone turns, or the network makes the browser send a smaller picture.
    void ChooseOutput()
    {
        for (var i = 0; ; i++)
        {
            using var type = _mft.GetOutputAvailableType(0, i); // throws after the last one
            if (type.GetGUID(MediaTypeAttributeKeys.Subtype) != NV12) continue;
            _mft.SetOutputType(0, type, 0);
            var size = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
            (_w, _h) = (_stride, _rows) = ((int)(size >> 32), (int)(size & 0xffffffff)); // whole 16-pixel blocks…
            if (type.GetBlobSize(MediaTypeAttributeKeys.MinimumDisplayAperture, out var n).Success && n >= 16)
            {
                var area = type.GetBlob(MediaTypeAttributeKeys.MinimumDisplayAperture); // …of which this is the picture
                _w = Math.Min(_stride, BinaryPrimitives.ReadInt32LittleEndian(area.AsSpan(8)));
                _h = Math.Min(_rows, BinaryPrimitives.ReadInt32LittleEndian(area.AsSpan(12)));
            }
            if (_w < 2 || _h < 2 || _stride < _w || _rows < _h)
                throw new InvalidOperationException($"Invalid decoded NV12 frame size {_w}x{_h} (stride {_stride}, rows {_rows})");
            _outSize = Math.Max((int)_mft.GetOutputStreamInfo(0).Size, _stride * _rows * 3 / 2);
            return;
        }
    }

    /// Throws SharpGenException when the data makes no sense: start again with a new decoder and a keyframe.
    public void Decode(byte[] annexB, Picture picture)
    {
        if (annexB.Length == 0) return;
        using var sample = MediaFactory.MFCreateSample();
        using (var buf = MediaFactory.MFCreateMemoryBuffer(annexB.Length))
        {
            buf.Lock(out var p, out _, out _);
            Marshal.Copy(annexB, 0, p, annexB.Length);
            buf.Unlock();
            buf.CurrentLength = annexB.Length;
            sample.AddBuffer(buf);
        }
        sample.SampleTime = _count++ * 333333;
        _mft.ProcessInput(0, sample, 0);
        while (true)
        {
            using var own = MediaFactory.MFCreateSample();
            using (var mem = MediaFactory.MFCreateMemoryBuffer(_outSize)) own.AddBuffer(mem);
            var odb = new OutputDataBuffer { StreamID = 0, Sample = own };
            var hr = _mft.ProcessOutput(ProcessOutputFlags.None, 1, ref odb, out _); // returns the HRESULT instead of throwing
            odb.Events?.Dispose();
            if (hr.Code == NeedMoreInput) return;
            if (hr.Code == StreamChange) { ChooseOutput(); continue; }
            hr.CheckError();
            using var mb = own.ConvertToContiguousBuffer();
            mb.Lock(out var data, out _, out var len);
            try { if (len >= _stride * _rows * 3 / 2) picture(data, _stride, _rows, _w, _h); }
            finally { mb.Unlock(); }
        }
    }

    public void Dispose()
    {
        _mft?.Dispose();
        try { _act.ShutdownObject(); } catch (SharpGenException) { }
        _acts.Dispose();
    }
}

public static class Nv12
{
    /// The whole picture as large as it fits in the middle of dst (dw × dh), black around it: a phone held upright is a band in the middle.
    public static unsafe void Fit(nint src, int stride, int rows, int w, int h, byte[] dst, int dw, int dh)
    {
        if (w < 2 || h < 2 || w > stride || h > rows || dst.Length < dw * dh * 3 / 2) throw new ArgumentException("NV12 size");
        var scale = Math.Min((double)dw / w, (double)dh / h);
        int tw = Math.Clamp((int)Math.Round(w * scale) & ~1, 2, dw), th = Math.Clamp((int)Math.Round(h * scale) & ~1, 2, dh);
        int ox = (dw - tw) / 2 & ~1, oy = (dh - th) / 2 & ~1;
        if (tw != dw || th != dh) { dst.AsSpan(0, dw * dh).Fill(16); dst.AsSpan(dw * dh, dw * dh / 2).Fill(128); }
        fixed (byte* d = dst)
        {
            Plane((byte*)src, stride, w, h, 1, d + oy * dw + ox, dw, tw, th);
            Plane((byte*)src + stride * rows, stride, w / 2, h / 2, 2, d + dw * dh + oy / 2 * dw + ox, dw, tw / 2, th / 2);
        }
    }

    /// One plane, bilinear; `ch` bytes per sample (2 for the interleaved colours).
    static unsafe void Plane(byte* s, int stride, int w, int h, int ch, byte* d, int dstride, int tw, int th)
    {
        if (tw == w && th == h)
        {
            for (var y = 0; y < h; y++) Buffer.MemoryCopy(s + (nint)y * stride, d + y * dstride, w * ch, w * ch);
            return;
        }
        var xs = stackalloc int[tw]; // column of the left sample, and how much of the right one (0..255)
        var fx = stackalloc int[tw];
        for (var x = 0; x < tw; x++) (xs[x], fx[x]) = At(x, tw, w);
        for (var y = 0; y < th; y++)
        {
            var (sy, fy) = At(y, th, h);
            byte* a = s + (nint)sy * stride, b = sy + 1 < h ? a + stride : a, o = d + y * dstride;
            for (var x = 0; x < tw; x++)
            {
                int l = xs[x] * ch, r = xs[x] + 1 < w ? l + ch : l, f = fx[x];
                for (var c = 0; c < ch; c++)
                {
                    int top = a[l + c] * (256 - f) + a[r + c] * f, low = b[l + c] * (256 - f) + b[r + c] * f;
                    *o++ = (byte)((top * (256 - fy) + low * fy + 32768) >> 16);
                }
            }
        }
    }

    static (int, int) At(int i, int to, int from)
    {
        var p = Math.Clamp((i + 0.5) * from / to - 0.5, 0, from - 1);
        return ((int)p, (int)((p - (int)p) * 256));
    }
}
