using System.Runtime.InteropServices;
using System.Text;
using Pcc.Remote;

namespace Pcc.Files;

/// Files on the PC's clipboard, as Explorer's Copy and Paste use them (CF_HDROP).
public static class FileClipboard
{
    const uint CfHdrop = 15;

    /// The files copied on the PC. Version: a number that changes at every copy.
    public static (uint Version, string[] Paths) Read()
    {
        var version = ClipboardSync.GetClipboardSequenceNumber();
        if (!ClipboardSync.IsClipboardFormatAvailable(CfHdrop) || !ClipboardSync.Open()) return (version, []);
        try { return (version, ClipboardSync.GetClipboardData(CfHdrop) is var h && h != IntPtr.Zero ? Unpack(h) : []); }
        finally { ClipboardSync.CloseClipboard(); }
    }

    public static bool Write(string[] paths) => ClipboardSync.Put(CfHdrop, Pack(paths));

    /// The window in front shows files: only there is Ctrl+C sure to copy them (in a terminal it stops the program that is running).
    public static bool InExplorer()
    {
        var name = new StringBuilder(64);
        return GetClassName(GetForegroundWindow(), name, name.Capacity) > 0 && name.ToString() is "CabinetWClass" or "Progman" or "WorkerW";
    }

    /// DROPFILES: 20 bytes of header (where the names start, a point, two flags: the second says wide characters), then the names, each closed by a zero, and one more zero.
    internal static byte[] Pack(string[] paths) =>
        [20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, .. Encoding.Unicode.GetBytes(string.Join('\0', paths) + "\0\0")];

    internal static string[] Unpack(IntPtr drop)
    {
        var names = new string[DragQueryFile(drop, uint.MaxValue, null, 0)];
        for (var i = 0; i < names.Length; i++)
        {
            var sb = new StringBuilder((int)DragQueryFile(drop, (uint)i, null, 0) + 1);
            DragQueryFile(drop, (uint)i, sb, (uint)sb.Capacity);
            names[i] = sb.ToString();
        }
        return names;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr drop, uint i, StringBuilder? name, uint size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
}
