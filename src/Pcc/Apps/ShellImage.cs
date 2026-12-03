using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Pcc.Apps;

/// Windows' own icons and thumbnails (IShellItemImageFactory) as PNG: app icons, file thumbnails for any type the shell knows.
public static class ShellImage
{
    /// iconOnly: the type/app icon; otherwise a content thumbnail when one exists (photos, videos, PDFs, Office files).
    public static byte[]? Png(string parsingName, int size, bool iconOnly)
    {
        byte[]? png = null;
        var t = new Thread(() =>
        {
            try
            {
                if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory) != 0) return;
                try
                {
                    // SIIGBF_BIGGERSIZEOK | (ICONONLY or THUMBNAILONLY)
                    if (factory.GetImage(new SIZE { cx = size, cy = size }, 0x1 | (iconOnly ? 0x4 : 0x8), out var hbmp) != 0) return;
                    try { png = ToPng(hbmp); } finally { DeleteObject(hbmp); }
                }
                finally { Marshal.ReleaseComObject(factory); }
            }
            catch { }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(8000);
        return png;
    }

    // HBITMAP from the shell is 32bpp premultiplied BGRA, bottom-up: copy rows so transparency survives
    static byte[] ToPng(IntPtr hbmp)
    {
        var bm = new BITMAP();
        GetObject(hbmp, Marshal.SizeOf<BITMAP>(), ref bm);
        var bytes = new byte[bm.bmWidthBytes * bm.bmHeight];
        if (bm.bmBits != IntPtr.Zero) Marshal.Copy(bm.bmBits, bytes, 0, bytes.Length);
        else
        {
            var info = new BITMAPINFOHEADER { biSize = 40, biWidth = bm.bmWidth, biHeight = -bm.bmHeight, biPlanes = 1, biBitCount = 32 };
            var dc = GetDC(IntPtr.Zero);
            try { GetDIBits(dc, hbmp, 0, (uint)bm.bmHeight, bytes, ref info, 0); } finally { ReleaseDC(IntPtr.Zero, dc); }
            bm.bmWidthBytes = bm.bmWidth * 4;
        }
        using var bmp = new Bitmap(bm.bmWidth, bm.bmHeight, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, bm.bmWidth, bm.bmHeight), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < bm.bmHeight; y++) Marshal.Copy(bytes, y * bm.bmWidthBytes, data.Scan0 + y * data.Stride, Math.Min(bm.bmWidthBytes, data.Stride));
        }
        finally { bmp.UnlockBits(data); }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbmp); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref BITMAP bm);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
}
