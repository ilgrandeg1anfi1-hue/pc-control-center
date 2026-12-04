using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Pcc.Remote;

/// Text clipboard shared with the remote viewer. Runs on its own STA thread attached to the input desktop
/// (same window station as the user, so it is the user's clipboard). Polls the sequence number twice a second.
public sealed class ClipboardSync : IDisposable
{
    public const int MaxChars = 100_000;
    readonly BlockingCollection<string> _set = new(8);
    readonly Action<string> _changed;
    readonly Thread _thread;
    volatile bool _stop;

    public ClipboardSync(Action<string> changed)
    {
        _changed = changed;
        _thread = new Thread(Run) { IsBackground = true, Name = "pcc-clipboard" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// Puts text from the viewer on the PC's clipboard.
    public void Set(string text) => _set.TryAdd(text.Length > MaxChars ? text[..MaxChars] : text);

    void Run()
    {
        Desk.Attach();
        var seen = GetClipboardSequenceNumber(); // only changes after the viewer connected are sent
        while (!_stop)
        {
            if (_set.TryTake(out var text, 500))
            {
                Desk.Attach();
                try { System.Windows.Forms.Clipboard.SetText(text); } catch (ExternalException) { } // another app holds the clipboard: give up this once
                seen = GetClipboardSequenceNumber();
                continue;
            }
            Desk.Attach();
            var now = GetClipboardSequenceNumber();
            if (now == seen) continue;
            seen = now;
            try
            {
                if (!System.Windows.Forms.Clipboard.ContainsText()) continue;
                var s = System.Windows.Forms.Clipboard.GetText();
                if (s.Length > 0) _changed(s.Length > MaxChars ? s[..MaxChars] : s);
            }
            catch (ExternalException) { }
        }
        Desk.Detach();
    }

    public void Dispose() { _stop = true; _set.CompleteAdding(); }

    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
}
