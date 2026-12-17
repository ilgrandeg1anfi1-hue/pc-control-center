using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Pcc.Remote;

/// Fallback desktop capture via GDI BitBlt into a reusable top-down 32bpp BGRA DIB section.
/// Used when DXGI Desktop Duplication stalls (physical monitor off / DisplayPort standby / simulated headless display)
/// or is unavailable (DuplicateOutput unsupported). Uploads directly into the existing D3D11 BGRA texture so the
/// GPU VideoProcessor (NV12) and hardware/software H.264 encoder pipeline stay unchanged.
sealed class GdiCapture : IDisposable
{
    readonly int _x, _y, _w, _h, _rawW, _rawH;
    readonly ModeRotation _rotation;
    readonly IntPtr _memDc;
    readonly IntPtr _dib;
    readonly IntPtr _oldBmp;
    readonly IntPtr _bits;
    readonly int _byteLen;
    readonly byte[] _prev;
    readonly byte[]? _rotBuf;
    bool _hasPrev;

    // cursor tracking for fallback mode (when DXGI does not deliver cursor updates)
    int _lastCurX = int.MinValue, _lastCurY = int.MinValue;
    bool _lastCurVisible;
    IntPtr _lastCursorHandle;

    public GdiCapture(int x, int y, int srcW, int srcH, ModeRotation rotation)
    {
        _x = x; _y = y; _w = srcW; _h = srcH; _rotation = rotation;
        var sideways = rotation is ModeRotation.Rotate90 or ModeRotation.Rotate270;
        _rawW = sideways ? srcH : srcW;
        _rawH = sideways ? srcW : srcH;
        _byteLen = srcW * srcH * 4;
        _prev = new byte[_byteLen];
        if (rotation != ModeRotation.Identity && rotation != ModeRotation.Unspecified)
            _rotBuf = new byte[_byteLen];

        var screenDc = GetDC(IntPtr.Zero);
        try
        {
            _memDc = CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC failed");
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = srcW,
                biHeight = -srcH, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB (BGRA)
            };
            _dib = CreateDIBSection(_memDc, ref bmi, 0 /* DIB_RGB_COLORS */, out _bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || _bits == IntPtr.Zero)
            {
                DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
                throw new InvalidOperationException("CreateDIBSection failed");
            }
            _oldBmp = SelectObject(_memDc, _dib);
        }
        finally
        {
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// Captures the desktop rectangle. Returns true if pixels changed (or force == true) and uploads into `bgra`.
    public unsafe bool Capture(ID3D11DeviceContext ctx, ID3D11Texture2D bgra, bool force)
    {
        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            const uint SRCCOPY = 0x00CC0020;
            const uint CAPTUREBLT = 0x40000000;
            if (!BitBlt(_memDc, 0, 0, _w, _h, screenDc, _x, _y, SRCCOPY | CAPTUREBLT))
                return false;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        var cur = new ReadOnlySpan<byte>((void*)_bits, _byteLen);
        var changed = !_hasPrev || !cur.SequenceEqual(_prev);
        if (!changed && !force) return false;
        if (changed)
        {
            cur.CopyTo(_prev);
            _hasPrev = true;
        }

        if (_rotBuf is not null)
        {
            UnrotateToRaw(cur, _rotBuf, _w, _h, _rotation);
            fixed (byte* p = _rotBuf)
                ctx.UpdateSubresource(bgra, 0, null, (IntPtr)p, (uint)(_rawW * 4), 0);
        }
        else
        {
            ctx.UpdateSubresource(bgra, 0, null, _bits, (uint)(_rawW * 4), 0);
        }
        return true;
    }

    /// Polls cursor position and shape in GDI fallback mode, emitting updates only when changed.
    public void PollCursor(Action<byte[]> send)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci)) return;
        var visible = (ci.flags & 1 /* CURSOR_SHOWING */) != 0;
        var relX = ci.ptScreenPos.X - _x;
        var relY = ci.ptScreenPos.Y - _y;
        if (visible != _lastCurVisible || relX != _lastCurX || relY != _lastCurY)
        {
            _lastCurVisible = visible;
            _lastCurX = relX;
            _lastCurY = relY;
            var pos = new byte[10];
            pos[0] = Msg.CursorPos;
            pos[1] = (byte)(visible ? 1 : 0);
            BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(2), (float)relX / _w);
            BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(6), (float)relY / _h);
            send(pos);
        }
        if (visible && ci.hCursor != IntPtr.Zero && ci.hCursor != _lastCursorHandle)
        {
            _lastCursorHandle = ci.hCursor;
            if (CursorFromHandle(ci.hCursor) is { } shapeMsg) send(shapeMsg);
        }
    }

    /// Inverse-rotates an upright GDI BGRA image back into DXGI's raw buffer orientation so the existing VideoProcessor rotation renders it upright.
    internal static void UnrotateToRaw(ReadOnlySpan<byte> src, Span<byte> dst, int w, int h, ModeRotation rot)
    {
        var s = MemoryMarshal.Cast<byte, uint>(src);
        var d = MemoryMarshal.Cast<byte, uint>(dst);
        switch (rot)
        {
            case ModeRotation.Rotate90:
                // VideoProcessor rotates 90 deg CW: upright (x, y) came from raw (y, h' - 1 - x) where raw is h x w
                // Inverse: raw(rx, ry) = upright(w - 1 - ry, rx) -> Wait: CW90 maps (rx, ry) -> (rawH - 1 - ry, rx)
                // So upright (ux, uy) = raw(uy, w - 1 - ux) => raw(rx, ry) with rawW=h, rawH=w: ux = w - 1 - ry, uy = rx
                for (var uy = 0; uy < h; uy++)
                    for (var ux = 0; ux < w; ux++)
                        d[(w - 1 - ux) * h + uy] = s[uy * w + ux];
                break;
            case ModeRotation.Rotate180:
                for (var uy = 0; uy < h; uy++)
                    for (var ux = 0; ux < w; ux++)
                        d[(h - 1 - uy) * w + (w - 1 - ux)] = s[uy * w + ux];
                break;
            case ModeRotation.Rotate270:
                // CW270 (90 CCW) maps raw(rx, ry) -> upright(ry, rawW - 1 - rx) where rawW=h, rawH=w
                // So raw(rx, ry) = upright(ry, h - 1 - rx) => for upright(ux, uy): rx = h - 1 - uy, ry = ux
                for (var uy = 0; uy < h; uy++)
                    for (var ux = 0; ux < w; ux++)
                        d[ux * h + (h - 1 - uy)] = s[uy * w + ux];
                break;
            default:
                src.CopyTo(dst);
                break;
        }
    }

    static byte[]? CursorFromHandle(IntPtr hCursor)
    {
        if (!GetIconInfo(hCursor, out var ii)) return null;
        try
        {
            var bmpHandle = ii.hbmColor != IntPtr.Zero ? ii.hbmColor : ii.hbmMask;
            if (bmpHandle == IntPtr.Zero) return null;
            if (GetObject(bmpHandle, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0) return null;
            int w = bm.bmWidth, h = ii.hbmColor != IntPtr.Zero ? Math.Abs(bm.bmHeight) : Math.Abs(bm.bmHeight) / 2;
            if (w <= 0 || h <= 0 || w > 128 || h > 128) return null;

            var screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;
            var memDc = CreateCompatibleDC(screenDc);
            try
            {
                if (memDc == IntPtr.Zero) return null;
                // Monochrome cursor (e.g. text I-beam): extract raw 1bpp AND+XOR mask and reuse Cursor.ToRgba
                // so black outlines and XOR pixels stay visible instead of becoming alpha=0 on a black DIB.
                if (ii.hbmColor == IntPtr.Zero && ii.hbmMask != IntPtr.Zero)
                {
                    var pitch = ((w + 31) / 32) * 4; // 1bpp DIB rows are DWORD-aligned
                    var maskH = h * 2;
                    var maskBuf = new byte[pitch * maskH];
                    var mbmi = new BITMAPINFO1BPP
                    {
                        Header = new BITMAPINFOHEADER
                        {
                            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                            biWidth = w,
                            biHeight = -maskH, // top-down
                            biPlanes = 1,
                            biBitCount = 1,
                            biCompression = 0,
                        },
                        Color0 = 0x00000000,
                        Color1 = 0x00FFFFFF,
                    };
                    if (GetDIBits(memDc, ii.hbmMask, 0, (uint)maskH, maskBuf, ref mbmi, 0) > 0)
                    {
                        var shape = new OutduplPointerShapeInfo
                        {
                            Type = 1,
                            Width = (uint)w,
                            Height = (uint)maskH,
                            Pitch = (uint)pitch,
                            HotSpot = new Vortice.Mathematics.Int2(Math.Clamp(ii.xHotspot, 0, w - 1), Math.Clamp(ii.yHotspot, 0, h - 1)),
                        };
                        return Cursor.ToRgba(maskBuf, shape);
                    }
                }

                var bmi = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = w,
                    biHeight = -h,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                };
                var dib = CreateDIBSection(memDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || bits == IntPtr.Zero) return null;
                var old = SelectObject(memDc, dib);
                try
                {
                    // Draw on transparent black; for monochrome/masked icons DrawIconEx handles AND/XOR masks cleanly
                    var byteLen = w * h * 4;
                    var raw = new byte[byteLen];
                    Marshal.Copy(raw, 0, bits, byteLen);
                    DrawIconEx(memDc, 0, 0, hCursor, w, h, 0, IntPtr.Zero, 0x0003 /* DI_NORMAL */);
                    Marshal.Copy(bits, raw, 0, byteLen);

                    // Check if alpha channel is all-zero (legacy non-alpha monochrome cursor): derive alpha from mask if needed
                    var hasAlpha = false;
                    for (var i = 3; i < raw.Length; i += 4) if (raw[i] != 0) { hasAlpha = true; break; }
                    if (!hasAlpha)
                    {
                        for (var i = 0; i < raw.Length; i += 4)
                            if ((raw[i] | raw[i + 1] | raw[i + 2]) != 0) raw[i + 3] = 255;
                    }

                    var msg = new byte[9 + byteLen];
                    msg[0] = Msg.CursorShape;
                    BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(1), (ushort)w);
                    BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(3), (ushort)h);
                    BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(5), (ushort)Math.Clamp(ii.xHotspot, 0, w - 1));
                    BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(7), (ushort)Math.Clamp(ii.yHotspot, 0, h - 1));
                    var dst = msg.AsSpan(9);
                    for (var i = 0; i < byteLen; i += 4)
                    {
                        dst[i] = raw[i + 2];     // R
                        dst[i + 1] = raw[i + 1]; // G
                        dst[i + 2] = raw[i];     // B
                        dst[i + 3] = raw[i + 3]; // A
                    }
                    return msg;
                }
                finally
                {
                    SelectObject(memDc, old);
                    DeleteObject(dib);
                }
            }
            finally
            {
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
        finally
        {
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
        }
    }

    public void Dispose()
    {
        if (_memDc != IntPtr.Zero)
        {
            if (_oldBmp != IntPtr.Zero) SelectObject(_memDc, _oldBmp);
            if (_dib != IntPtr.Zero) DeleteObject(_dib);
            DeleteDC(_memDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFO1BPP
    {
        public BITMAPINFOHEADER Header;
        public uint Color0, Color1;
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT ptScreenPos; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr ho);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO pci);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFO1BPP lpbmi, uint usage);
    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);
}
