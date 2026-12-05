using System.Diagnostics;

namespace Pcc.Apps;

/// The Start menu's app list (shell:AppsFolder): what can be launched, with icons.
public static class Launcher
{
    public sealed record StartApp(string Id, string Name);

    static (long At, List<StartApp> Apps) _cache;

    public static List<StartApp> List()
    {
        if (Environment.TickCount64 - _cache.At < 60_000 && _cache.Apps is not null) return _cache.Apps;
        var list = new List<StartApp>();
        // Shell.Application wants an STA thread
        var t = new Thread(() =>
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name, path = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                    if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("disinstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue; // web links in the Start menu
                    list.Add(new StartApp(path, name));
                }
            }
            catch { }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        if (!t.Join(20000)) return _cache.Apps ?? []; // the thread is still adding to `list`: reading it now would throw
        var apps = list.DistinctBy(a => a.Id).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _cache = (Environment.TickCount64, apps);
        return apps;
    }

    public static bool Launch(string id)
    {
        if (!List().Any(a => a.Id == id)) return false; // only what the Start menu offers
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"shell:AppsFolder\\{id}\"") { UseShellExecute = false })?.Dispose();
        return true;
    }

    static readonly Dictionary<string, byte[]?> Icons = [];

    /// 64px PNG of the app's icon (Windows' own icon provider), cached.
    public static byte[]? Icon(string id)
    {
        lock (Icons) if (Icons.TryGetValue(id, out var cached)) return cached;
        var png = ShellImage.Png("shell:AppsFolder\\" + id, 64, iconOnly: true);
        lock (Icons) { if (Icons.Count > 2000) Icons.Clear(); Icons[id] = png; }
        return png;
    }
}
