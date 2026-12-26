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
        using var self = Process.GetCurrentProcess();
        var session = self.SessionId;
        var targets = new List<Process>();
        foreach (var p in Process.GetProcesses())
        {
            var keep = false;
            try { keep = p.SessionId == session && ShouldClose(p.ProcessName, Path(p)); }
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
    /// Returns how many have gone.
    public static async Task<int> End(IReadOnlyCollection<Process> targets, bool tree)
    {
        var asked = targets.Count(p => { try { return p.CloseMainWindow(); } catch { return false; } });
        var deadline = Environment.TickCount64 + (asked > 0 ? 10_000 : 0);
        while (Environment.TickCount64 < deadline && targets.Any(Running)) await Task.Delay(250);
        return targets.Count(p => { try { if (!p.HasExited) p.Kill(tree); return true; } catch { return false; } });
    }

    static bool Running(Process p) { try { return !p.HasExited; } catch { return false; } }
    static string? Path(Process p) { try { return p.MainModule?.FileName; } catch { return null; } }
}
