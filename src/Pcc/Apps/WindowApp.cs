using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Pcc.Apps;

/// The app a window belongs to, with the name and the icon the taskbar gives it ("Word", not "WINWORD").
public static class WindowApp
{
    static readonly ConcurrentDictionary<string, string?> Descriptions = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, byte[]?> Icons = new(StringComparer.OrdinalIgnoreCase);

    public static string Name(IntPtr window, uint pid, string process)
    {
        var (aumid, exe) = Identity(window, pid);
        if (aumid is not null && Toasts.Name(aumid) is (var name, true)) return name;
        return exe is null ? process : Descriptions.GetOrAdd(exe, Description) ?? process;
    }

    /// PNG, or null when Windows has none.
    public static byte[]? Icon(long handle)
    {
        var h = (IntPtr)handle;
        if (GetWindowThreadProcessId(h, out var pid) == 0) return null;
        var (aumid, exe) = Identity(h, pid);
        return (aumid is null ? null : Draw("shell:AppsFolder\\" + aumid)) ?? (exe is null ? null : Draw(exe));
    }

    static byte[]? Draw(string item) => Icons.GetOrAdd(item, i => ShellImage.Png(i, 96, iconOnly: true));

    static string? Description(string exe)
    {
        try { return FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim() is { Length: > 0 } d ? d : null; }
        catch (FileNotFoundException) { return null; } // updated or removed while it runs
    }

    /// The id of the app: on the window itself (Office, web apps installed by a browser, Store apps) or of the package of its process.
    static (string? Aumid, string? Exe) Identity(IntPtr window, uint pid)
    {
        string? aumid = IdOf(window), exe = null;
        var p = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (p == IntPtr.Zero) return (aumid, null);
        try
        {
            var sb = new StringBuilder(1024);
            var len = sb.Capacity;
            if (QueryFullProcessImageName(p, 0, sb, ref len)) exe = sb.ToString();
            var id = new StringBuilder(512);
            var n = (uint)id.Capacity;
            if (aumid is null && GetApplicationUserModelId(p, ref n, id) == 0) aumid = id.ToString();
        }
        finally { CloseHandle(p); }
        return (aumid, exe);
    }

    static string? IdOf(IntPtr window)
    {
        if (SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var store) != 0) return null;
        try
        {
            var key = new PropertyKey { Set = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 }; // System.AppUserModel.ID
            if (store.GetValue(ref key, out var v) != 0) return null;
            try { return v.Type == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(v.Value) : null; }
            finally { PropVariantClear(ref v); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Set; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr Value, More; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint i, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder s, ref int n);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref uint len, StringBuilder id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
