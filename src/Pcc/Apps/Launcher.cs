using System.Diagnostics;

namespace Pcc.Apps;

/// The Start menu's app list (shell:AppsFolder): what can be launched, with icons.
public static class Launcher
{
    /// Process: the name of the program it starts, as the running ones are called; null for Store apps and when it does not tell which app it is.
    public sealed record StartApp(string Id, string Name, string? Process = null);

    /// Programs that only start another one, or run anything: their name says nothing about the app, and closing them would close others.
    static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
        { "chrome_proxy", "msedge_proxy", "brave_proxy", "update", "cmd", "powershell", "pwsh", "mmc", "explorer", "rundll32", "wscript", "cscript", "mshta", "msiexec", "java", "javaw", "python", "pythonw" };

    /// Some shortcuts start an updater (Update.exe --processStart App.exe): the program is the one it names.
    internal static string? ProcessOf(string? target, string? args)
    {
        if (target is null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(args ?? "", "--processStart[ =]\"?([^\"\\s]+)\\.exe", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var name = m.Success ? m.Groups[1].Value : Path.GetFileNameWithoutExtension(target);
        return Hosts.Contains(name) ? null : name;
    }

    sealed record CacheEntry(long At, List<StartApp> Apps);
    static readonly Lock CacheGate = new();
    static CacheEntry? _cache;

    static void ReleaseCom(object? o)
    {
        if (o is not null && System.Runtime.InteropServices.Marshal.IsComObject(o))
            try { System.Runtime.InteropServices.Marshal.ReleaseComObject(o); } catch { }
    }

    public static List<StartApp> List()
    {
        lock (CacheGate)
        {
            if (_cache is { } c && Environment.TickCount64 - c.At < 60_000) return c.Apps;
            var list = new List<StartApp>();
            // Shell.Application wants an STA thread
            var t = new Thread(() =>
            {
                object? shellObj = null, folderObj = null, itemsObj = null;
                try
                {
                    shellObj = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                    dynamic shell = shellObj;
                    folderObj = shell.NameSpace("shell:AppsFolder");
                    if (folderObj is null) return;
                    dynamic folder = folderObj;
                    itemsObj = folder.Items();
                    dynamic items = itemsObj;
                    foreach (dynamic item in items)
                    {
                        try
                        {
                            string name = item.Name, path = item.Path;
                            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                            if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("disinstall", StringComparison.OrdinalIgnoreCase)) continue;
                            if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue; // web links in the Start menu
                            string? process = null;
                            try { process = ProcessOf(item.ExtendedProperty("System.Link.TargetParsingPath") as string, item.ExtendedProperty("System.Link.Arguments") as string); } catch { }
                            list.Add(new StartApp(path, name, process));
                        }
                        finally { ReleaseCom(item); }
                    }
                }
                catch { }
                finally { ReleaseCom(itemsObj); ReleaseCom(folderObj); ReleaseCom(shellObj); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            if (!t.Join(20000)) return _cache?.Apps ?? []; // the thread is still adding to `list`: reading it now would throw
            var apps = list.DistinctBy(a => a.Id).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            _cache = new CacheEntry(Environment.TickCount64, apps);
            return apps;
        }
    }

    public static bool Launch(string id)
    {
        if (!List().Any(a => a.Id == id)) return false; // only what the Start menu offers
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var psi = new ProcessStartInfo(explorer) { UseShellExecute = false };
        psi.ArgumentList.Add($"shell:AppsFolder\\{id}");
        Process.Start(psi)?.Dispose();
        return true;
    }

    static readonly Dictionary<string, byte[]?> Icons = [];

    /// 64px PNG of the app's icon (Windows' own icon provider), cached.
    /// Allows known Start menu apps (whose AUMIDs can include {GUID}\...\app.exe) and plain UWP AUMIDs (no traversal/UNC).
    public static byte[]? Icon(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 260 || id.IndexOfAny(['\0', '/']) >= 0 || id.Contains("..") || id.StartsWith(@"\\", StringComparison.Ordinal))
            return null;
        if (!List().Any(a => a.Id == id) && (!id.Contains('!') || id.IndexOfAny(['\\', ':']) >= 0))
            return null;
        lock (Icons) if (Icons.TryGetValue(id, out var cached)) return cached;
        var png = ShellImage.Png("shell:AppsFolder\\" + id, 64, iconOnly: true);
        lock (Icons) { if (Icons.Count > 2000) Icons.Clear(); Icons[id] = png; }
        return png;
    }
}
