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
                        SetText(text);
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
    static bool Open()
    {
        for (var i = 0; ; i++)
        {
            if (OpenClipboard(IntPtr.Zero)) return true;
            if (i == 9) return false;
            Thread.Sleep(20);
        }
    }

    static void SetText(string text)
    {
        if (!Open()) return;
        IntPtr hMem = IntPtr.Zero;
        try
        {
            if (!EmptyClipboard()) return;
            var bytes = (nuint)((text.Length + 1) * sizeof(char));
            hMem = GlobalAlloc(GmemMoveable, bytes);
            if (hMem == IntPtr.Zero) return;
            var ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero) return;
            try
            {
                Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                Marshal.WriteInt16(ptr, text.Length * sizeof(char), 0);
            }
            finally { GlobalUnlock(hMem); }
            if (SetClipboardData(CfUnicodeText, hMem) != IntPtr.Zero) hMem = IntPtr.Zero; // OS owns hMem now
        }
        finally
        {
            if (hMem != IntPtr.Zero) GlobalFree(hMem);
            CloseClipboard();
        }
    }

    static string? GetText()
    {
        if (!IsClipboardFormatAvailable(CfUnicodeText) || !Open()) return null;
        try
        {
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

    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr hMem);
}
