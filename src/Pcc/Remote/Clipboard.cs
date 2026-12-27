using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Pcc.Remote;

/// Text clipboard shared with the remote viewer. Uses Win32 clipboard APIs directly (no STA/OLE hidden window,
/// so Desk.Attach/Desk.Detach always succeed without leaking HDESK handles). Polls the sequence number twice a second.
public sealed class ClipboardSync : IDisposable
{
    public const int MaxChars = 100_000;
    const uint CfUnicodeText = 13;
    const uint GmemMoveable = 0x0002;

    readonly BlockingCollection<string> _set = new(8);
    readonly Action<string> _changed;
    readonly Thread _thread;
    volatile bool _stop;

    public ClipboardSync(Action<string> changed)
    {
        _changed = changed;
        _thread = new Thread(Run) { IsBackground = true, Name = "pcc-clipboard" };
        _thread.Start();
    }

    /// The clipboard without the remote desktop. text is null when there is none, or when it is marked as private.
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/u/clipboard", () => { var s = GetText(); return new { text = s?.Length > MaxChars ? s[..MaxChars] : s, cut = s?.Length > MaxChars }; });
        app.MapPost("/api/u/clipboard", (TextReq r) => string.IsNullOrEmpty(r.Text) ? Results.BadRequest(new { error = "There is no text to copy" })
            : PutText(r.Text) ? Results.Ok(new { cut = r.Text.Length > MaxChars }) : Results.Conflict(new { error = "Another program is using the clipboard: try again" }));
    }
    public record TextReq(string? Text);

    internal static bool PutText(string text) => Put(CfUnicodeText, System.Text.Encoding.Unicode.GetBytes((text.Length > MaxChars ? text[..MaxChars] : text) + '\0'));

    /// Puts text from the viewer on the PC's clipboard.
    public void Set(string? text)
    {
        if (string.IsNullOrEmpty(text) || _stop) return;
        try { _set.TryAdd(text.Length > MaxChars ? text[..MaxChars] : text); }
        catch (InvalidOperationException) { } // already disposed
    }

    void Run()
    {
        Desk.Attach();
        var seen = GetClipboardSequenceNumber(); // only changes after the viewer connected are sent
        while (!_stop)
        {
            try
            {
                if (_set.TryTake(out var text, 500))
                {
                    if (!string.IsNullOrEmpty(text))
                    {
                        Desk.Attach();
                        PutText(text);
                        seen = GetClipboardSequenceNumber();
                    }
                    continue;
                }
                Desk.Attach();
                var now = GetClipboardSequenceNumber();
                if (now == seen) continue;
                seen = now;
                var s = GetText();
                if (!string.IsNullOrEmpty(s)) _changed(s.Length > MaxChars ? s[..MaxChars] : s);
            }
            catch { } // never let a clipboard hiccup kill the desktop helper thread
        }
        Desk.Detach();
    }

    /// Another program (Windows' clipboard history, for one) often holds the clipboard for a moment right after a copy.
    internal static bool Open()
    {
        for (var i = 0; ; i++)
        {
            if (OpenClipboard(IntPtr.Zero)) return true;
            if (i == 9) return false;
            Thread.Sleep(20);
        }
    }

    /// Replaces what is on the clipboard. False when another program would not let go of it.
    internal static bool Put(uint format, byte[] data)
    {
        if (!Open()) return false;
        IntPtr hMem = IntPtr.Zero;
        try
        {
            if (!EmptyClipboard()) return false;
            hMem = GlobalAlloc(GmemMoveable, (nuint)data.Length);
            if (hMem == IntPtr.Zero) return false;
            var ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero) return false;
            try { Marshal.Copy(data, 0, ptr, data.Length); }
            finally { GlobalUnlock(hMem); }
            if (SetClipboardData(format, hMem) == IntPtr.Zero) return false;
            hMem = IntPtr.Zero; // OS owns hMem now
            return true;
        }
        finally
        {
            if (hMem != IntPtr.Zero) GlobalFree(hMem);
            CloseClipboard();
        }
    }

    /// Password managers mark what they copy as not to be kept or synced; `format` gives a format's number, or null if it is not there.
    internal static bool IsPrivate(Func<string, int?> format) =>
        format("ExcludeClipboardContentFromMonitorProcessing") is not null || format("Clipboard Viewer Ignore") is not null
        || format("CanIncludeInClipboardHistory") == 0 || format("CanUploadToCloudClipboard") == 0;

    /// With the clipboard open. A mark that is there but holds no number counts as 1.
    static int? Mark(string name)
    {
        var id = RegisterClipboardFormat(name);
        if (id == 0 || !IsClipboardFormatAvailable(id)) return null;
        var h = GetClipboardData(id);
        if (h == IntPtr.Zero || GlobalSize(h) < 4 || GlobalLock(h) is var p && p == IntPtr.Zero) return 1;
        try { return Marshal.ReadInt32(p); }
        finally { GlobalUnlock(h); }
    }

    static string? GetText()
    {
        if (!IsClipboardFormatAvailable(CfUnicodeText) || !Open()) return null;
        try
        {
            if (IsPrivate(Mark)) return null;
            var h = GetClipboardData(CfUnicodeText);
            if (h == IntPtr.Zero) return null;
            var sizeBytes = GlobalSize(h);
            if (sizeBytes < 2) return null;
            var ptr = GlobalLock(h);
            if (ptr == IntPtr.Zero) return null;
            try
            {
                var maxChars = (int)Math.Min((ulong)sizeBytes / 2, (ulong)MaxChars + 1);
                return Marshal.PtrToStringUni(ptr, maxChars).Split('\0', 2)[0];
            }
            finally { GlobalUnlock(h); }
        }
        finally { CloseClipboard(); }
    }

    public void Dispose()
    {
        _stop = true;
        _set.CompleteAdding();
        if (_thread.Join(1000)) _set.Dispose();
    }

    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll")] internal static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] internal static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] internal static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr hMem);
}
