using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace Pcc.Remote;

/// Where one is writing on the PC, for a small view that follows it: a place on the screen, never what is written.
static class Caret
{
    /// Tells every change until `stop`, null when what has the focus does not say. Also when the picture starts or goes to another monitor, where the same place
    /// is another one. On a thread of its own: a program that hangs holds up nothing else.
    public static void Watch(Action<Rectangle?> moved, CancellationToken stop) => new Thread(() =>
    {
        (Rectangle?, (int, int, int, int)) last = default;
        try
        {
            Desk.DpiAware(); // real pixels, as with the picture
            while (!stop.WaitHandle.WaitOne(120))
            {
                Rectangle? now = null;
                // a best-effort probe of a hostile/odd foreground window must never crash this SYSTEM process: a COM VARIANT it returns
                // can also make Convert.ToInt32 throw OverflowException/FormatException, so swallow anything that is not the session ending
                try { if (Desk.Attach() is not null) now = Read(); }
                catch (ObjectDisposedException) { throw; }
                catch (Exception) { } // it closed meanwhile, or does not let itself be asked
                var seen = (now, Streamer.Screen);
                if (seen == last || stop.IsCancellationRequested) continue;
                last = seen;
                moved(now);
            }
        }
        catch (ObjectDisposedException) { } // the session ended meanwhile
        finally { Desk.Detach(); }
    }) { IsBackground = true, Name = "pcc-caret" }.Start();

    /// thread: 0 is the one in front.
    internal static Rectangle? Read(uint thread = 0)
    {
        var g = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref g)) return null;
        // Windows' own: classic programs, Office, WPF
        var r = g.CaretRect;
        if (g.Caret != 0 && r.Bottom > r.Top)
        {
            MapWindowPoints(g.Caret, 0, ref r, 2);
            return Rectangle.FromLTRB(r.Left, r.Top, Math.Max(r.Right, r.Left + 1), r.Bottom);
        }
        if (g.Focus == 0) return null;
        // the one drawn for assistive technologies: Chrome, Edge and what is made with them
        var iid = typeof(Accessibility.IAccessible).GUID;
        if (AccessibleObjectFromWindow(g.Focus, 0xFFFFFFF8 /* OBJID_CARET */, ref iid, out var o) == 0 && o is Accessibility.IAccessible a && (Convert.ToInt32(a.get_accState(0)) & 0x8000 /* invisible */) == 0)
        {
            a.accLocation(out var x, out var y, out var w, out var h, 0);
            if (h > 0) return new Rectangle(x, y, Math.Max(1, w), h);
        }
        // UI Automation: Windows Terminal and the programs of Windows 11. Not to Chrome, which would slow down every page for it
        var name = new StringBuilder(64);
        GetClassName(g.Focus, name, name.Capacity);
        return name.ToString().StartsWith("Chrome_", StringComparison.Ordinal) ? null : FromAutomation();
    }

    [ThreadStatic] static IUIAutomation? _automation;

    static Rectangle? FromAutomation()
    {
        _automation ??= (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true)!)!;
        if (_automation.GetFocusedElement(out var e) != 0 || e is null || e.GetCurrentPattern(10014 /* text */, out var p) != 0 || p is not ITextPattern text) return null;
        if (text.GetSelection(out var all) != 0 || all is null || all.Length == 0) return null;
        var at = all.GetElement(0).Clone();
        at.ExpandToEnclosingUnit(0 /* character */); // nothing selected has no size
        return at.GetBoundingRectangles(out var b) == 0 && b is { Length: >= 4 } && b[3] > 0 ? new Rectangle((int)b[0], (int)b[1], 1, (int)b[3]) : null;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo { public int Size; public uint Flags; public IntPtr Active, Focus, Capture, Menu, Move, Caret; public Rect CaretRect; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect r, int points);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int max);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object? o);

    // the first methods of each interface, as they lie in UIAutomationClient.h; the ones not used only keep their place
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUIAutomation { void _1(); void _2(); void _3(); void _4(); void _5(); [PreserveSig] int GetFocusedElement(out IElement? e); }
    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IElement
    {
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13();
        [PreserveSig] int GetCurrentPattern(int id, [MarshalAs(UnmanagedType.IUnknown)] out object? pattern);
    }
    [ComImport, Guid("32EBA289-3583-42C9-9C59-3B6D9A1E9B6A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITextPattern { void _1(); void _2(); [PreserveSig] int GetSelection(out IRanges? ranges); }
    [ComImport, Guid("CE4AE76A-E717-4C98-81EA-47371D028EB6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRanges { int Length { get; } IRange GetElement(int i); }
    [ComImport, Guid("A543CC6A-F4AE-494B-8239-C814481187A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRange
    {
        IRange Clone(); void _2(); void _3(); void ExpandToEnclosingUnit(int unit); void _5(); void _6(); void _7();
        [PreserveSig] int GetBoundingRectangles([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_R8)] out double[]? rects);
    }
}
