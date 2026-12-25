using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace Pcc.Apps;

public sealed record InstalledApp(string Id, string Name, string? Publisher, string? Version, long? SizeKb, string? InstallDate, string Kind, bool CanUninstall);

/// Installed programs: registry Uninstall keys (machine, 32-bit, user) and Store/MSIX packages. Runs in the user helper.
public static class Installed
{
    static readonly (RegistryHive Hive, RegistryView View, string Tag)[] Roots =
        [(RegistryHive.LocalMachine, RegistryView.Registry64, "hklm"), (RegistryHive.LocalMachine, RegistryView.Registry32, "hklm32"), (RegistryHive.CurrentUser, RegistryView.Default, "hkcu")];
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledApp> List()
    {
        var list = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view, tag) in Roots)
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(UninstallKey);
            if (root is null) continue;
            foreach (var name in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(name);
                if (k?.GetValue("DisplayName") is not string display || string.IsNullOrWhiteSpace(display)) continue;
                if (k.GetValue("SystemComponent") is 1 || k.GetValue("ParentKeyName") is not null || k.GetValue("ReleaseType") is string rt && rt.Contains("Update")) continue;
                if (!seen.Add(display + "|" + k.GetValue("DisplayVersion"))) continue;
                var size = k.GetValue("EstimatedSize") is int s ? (long?)s : null;
                var hasUninstall = k.GetValue("UninstallString") is string || k.GetValue("QuietUninstallString") is string;
                list.Add(new InstalledApp($"{tag}:{name}", display.Trim(), k.GetValue("Publisher") as string, k.GetValue("DisplayVersion") as string,
                    size, k.GetValue("InstallDate") as string, "desktop", hasUninstall && k.GetValue("NoRemove") is not 1));
            }
        }
        try
        {
            // the package list is read every time (installs and removals show at once); only the slow per-package details are reused
            var known = _appx;
            var next = new Dictionary<string, InstalledApp?>();
            foreach (var p in new PackageManager().FindPackagesForUser(""))
            {
                var full = p.Id.FullName;
                if (!known.TryGetValue(full, out var app))
                {
                    try { app = Describe(p); } catch { continue; } // not cached: may be readable next time
                }
                next[full] = app;
                if (app is not null) list.Add(app);
            }
            _appx = next; // published, never mutated: concurrent readers are safe
        }
        catch { } // AppX deployment service unavailable
        return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // by package full name, which includes the version: DisplayName and PublisherDisplayName are resource lookups (most of this call's time)
    static Dictionary<string, InstalledApp?> _appx = [];

    /// The app row for a package, or null when it is not shown (frameworks, resources, system packages, no display name).
    static InstalledApp? Describe(Windows.ApplicationModel.Package p)
    {
        if (p.IsFramework || p.IsResourcePackage || p.IsBundle || p.SignatureKind == Windows.ApplicationModel.PackageSignatureKind.System) return null;
        var name = p.DisplayName;
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return null;
        var v = p.Id.Version;
        return new InstalledApp("appx:" + p.Id.FullName, name, SafePublisher(p), $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}", null,
            p.InstalledDate.ToString("yyyyMMdd"), "store", true);
    }

    static string? SafePublisher(Windows.ApplicationModel.Package p) { try { return p.PublisherDisplayName; } catch { return null; } }

    /// Starts the app's uninstaller in the user's session. Installers that need admin rights show their UAC prompt on the PC
    /// (approve it from the remote desktop). Store apps are removed directly.
    public static async Task<string?> Uninstall(string id)
    {
        if (id.StartsWith("appx:"))
        {
            // success is "no extended error": IsRegistered is about registration and was true for a failed removal too
            try
            {
                var op = await new PackageManager().RemovePackageAsync(id[5..]);
                return op.ExtendedErrorCode is null ? null : op.ErrorText is { Length: > 0 } t ? t : op.ExtendedErrorCode.Message;
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException) { return e.Message; }
        }
        var (hive, view, key) = Locate(id) ?? throw new ArgumentException("App not found");
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var root = baseKey.OpenSubKey(UninstallKey) ?? throw new ArgumentException("App not found");
        using var k = root.OpenSubKey(key) ?? throw new ArgumentException("App not found");
        if (k.GetValue("NoRemove") is 1 || k.GetValue("SystemComponent") is 1) throw new ArgumentException("This app cannot be uninstalled");
        var cmd = (k.GetValue("QuietUninstallString") ?? k.GetValue("UninstallString")) as string ?? throw new ArgumentException("This app has no uninstall program");
        var (exe, args) = Split(Environment.ExpandEnvironmentVariables(cmd));
        // MSI: "/I{GUID}" opens the repair dialog; "/X{GUID}" removes
        var exeName = Path.GetFileName(exe);
        if (exeName.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) || exeName.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
            args = Regex.Replace(args, @"/I\s*\{", "/X{", RegexOptions.IgnoreCase);
        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true })?.Dispose();
        return null;
    }

    static (RegistryHive, RegistryView, string)? Locate(string id)
    {
        var i = id.IndexOf(':');
        if (i < 0) return null;
        var tag = id[..i];
        var key = id[(i + 1)..];
        if (string.IsNullOrWhiteSpace(key) || key.Contains('\\') || key.Contains('/') || key.Contains("..")) return null;
        foreach (var (hive, view, t) in Roots) if (t == tag) return (hive, view, key);
        return null;
    }

    /// Splits a command line into executable and arguments (quoted or unquoted path).
    internal static (string Exe, string Args) Split(string cmd)
    {
        cmd = cmd.Trim();
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            return end < 0 ? (cmd.Trim('"'), "") : (cmd[1..end], cmd[(end + 1)..].Trim());
        }
        // unquoted path with spaces: take the longest prefix ending in .exe followed by whitespace or end
        var m = Regex.Match(cmd, @"^(.+\.exe)(?:\s+(.*))?$", RegexOptions.IgnoreCase);
        if (m.Success) return (m.Groups[1].Value, m.Groups[2].Value.Trim());
        // commands without .exe (e.g. "MsiExec /I{GUID}"): split on the first whitespace
        var sp = cmd.IndexOf(' ');
        return sp > 0 ? (cmd[..sp], cmd[(sp + 1)..].Trim()) : (cmd, "");
    }
}

/// Top-level windows of the user's session ("apps aperte"), close and focus.
public static class OpenWindows
{
    public sealed record Win(long Handle, string Title, int Pid, string Process, string App);

    public static List<Win> List()
    {
        var list = new List<Win>();
        var shell = GetShellWindow();
        EnumWindows((h, _) =>
        {
            if (h == shell || !IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            var ex = GetWindowLongPtr(h, -20 /* GWL_EXSTYLE */).ToInt64();
            if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
            if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var len = GetWindowTextLength(h);
            if (len == 0) return true;
            var sb = new System.Text.StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            GetWindowThreadProcessId(h, out var pid);
            string name;
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { name = "?"; }
            list.Add(new Win(h.ToInt64(), sb.ToString(), (int)pid, name, WindowApp.Name(h, pid, name)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// Asks the window to close (like clicking X): the app can still ask to save.
    public static bool Close(long handle) => IsWindow((IntPtr)handle) && PostMessage((IntPtr)handle, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);

    /// False when Windows did not let the window come to the front.
    public static bool Focus(long handle)
    {
        var h = (IntPtr)handle;
        if (!IsWindow(h)) return false;
        if (IsIconic(h)) ShowWindow(h, 9 /* SW_RESTORE */);
        return Front(h);
    }

    static bool Front(IntPtr h)
    {
        // Windows leaves the front to the program that had the last input: an empty mouse event, which moves nothing, counts as one
        SendInput(1, [Remote.Input.Mouse(0, 0, 0, 0)], Marshal.SizeOf<Remote.Input.INPUT>());
        SetForegroundWindow(h);
        for (var i = 0; ; i++)
        {
            if (GetAncestor(GetForegroundWindow(), 3 /* GA_ROOTOWNER: one of its dialogs is as good */) == h) return true;
            if (i == 10) return false;
            Thread.Sleep(20);
        }
    }

    /// Minimize or maximize from the phone (the window's own buttons are tiny on a phone screen).
    public static bool Show(long handle, string? show)
    {
        var h = (IntPtr)handle;
        if (!IsWindow(h) || show is not ("min" or "max")) return false;
        if (show == "max") { ShowWindow(h, 3 /* SW_MAXIMIZE */); Front(h); }
        else ShowWindow(h, 6 /* SW_MINIMIZE */);
        return true;
    }

    public static void Lock() => LockWorkStation();

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint which);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, Remote.Input.INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
}
