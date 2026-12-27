using System.Diagnostics;

namespace Pcc.Apps;

/// "Fuori casa", user helper: closes browsers, games and launchers. Here because closing a window politely only works from the user's session.
public static class HeavyApps
{
    static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "steam", "steamwebhelper", "EpicGamesLauncher", "Battle.net", "EADesktop", "UbisoftConnect", "GalaxyClient", "Discord", "Spotify" };

    static readonly string[] GameDirs = [@"\steamapps\common\", @"\Epic Games\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\Ubisoft Game Launcher\games\"];

    // remote access and PCC itself: closing them would cut the user off
    static readonly string[] Never = ["pcc", "tailscale", "tailscaled", "tailscale-ipn"];

    internal static bool ShouldClose(string name, string? path) =>
        !Never.Contains(name, StringComparer.OrdinalIgnoreCase)
        && (Names.Contains(name) || (path is not null && GameDirs.Any(d => path.Contains(d, StringComparison.OrdinalIgnoreCase))));

    /// Closes them (End). Returns the names.
    public static async Task<List<string>> Close()
    {
        var targets = new List<Process>();
        foreach (var p in Process.GetProcesses())
        {
            var keep = false;
            try { keep = Mine(p) && ShouldClose(p.ProcessName, Path(p)); }
            catch { } // exited or not ours
            if (keep) targets.Add(p);
            else p.Dispose();
        }
        try
        {
            await End(targets, tree: true);
            return targets.Select(p => { try { return p.ProcessName; } catch { return ""; } }).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        }
        finally { foreach (var p in targets) p.Dispose(); }
    }

    /// Asks each window to close, then ends what is still running after 10 s: all together, since without its other processes the window asked could not save.
    /// Without `force`, when a window is still there (it may be asking to save) everything stays open. Returns how many have gone.
    public static async Task<int> End(IReadOnlyCollection<Process> targets, bool tree, bool force = true, int wait = 10_000)
    {
        var windows = OpenWindows.List(); // CloseMainWindow asks one only for each process
        var deadline = Environment.TickCount64 + (targets.Any(Open) ? wait : 0);
        foreach (var p in targets)
            try
            {
                foreach (var w in windows) if (w.Pid == p.Id && w.Handle != p.MainWindowHandle) OpenWindows.Close(w.Handle);
                p.CloseMainWindow(); // not when a question of its own is already in front of it
            }
            catch { }
        while (Environment.TickCount64 < deadline && targets.Any(Running)) await Task.Delay(250);
        if (!force && targets.Any(Open)) return targets.Count(p => !Running(p));
        return targets.Count(p => { try { if (!p.HasExited) p.Kill(tree); return true; } catch { return false; } });
    }

    /// Of the user of this helper: those of another one signed in are neither seen nor closed.
    internal static bool Mine(Process p) { try { return p.SessionId == Session; } catch { return false; } }
    static readonly int Session = Process.GetCurrentProcess().SessionId;
    static bool Open(Process p) { try { p.Refresh(); return !p.HasExited && p.MainWindowHandle != 0; } catch { return false; } } // not one that went to the notification area
    static bool Running(Process p) { try { return !p.HasExited; } catch { return false; } }
    static string? Path(Process p) { try { return p.MainModule?.FileName; } catch { return null; } }
}
