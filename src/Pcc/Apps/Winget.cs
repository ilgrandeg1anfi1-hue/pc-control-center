using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Pcc.Apps;

/// App updates through winget, run as the user.
/// shortcut: parses winget's text table (column positions from the header); move to the WinGet COM API if the format changes.
public static class Winget
{
    public sealed record Update(string Name, string Id, string Version, string Available);

    static readonly SemaphoreSlim Busy = new(1, 1);

    public static async Task<(List<Update>? Updates, string? Error)> Updates(CancellationToken ct)
    {
        var (code, output) = await Run(["upgrade", "--accept-source-agreements", "--disable-interactivity"], ct, TimeSpan.FromMinutes(3));
        if (code is null) return (null, "winget is not installed (App Installer from the Microsoft Store).");
        if (code == -2) throw new OperationCanceledException(ct);
        if (code == -1) return (null, "winget did not respond within 3 minutes: try again later."); // not "everything up to date"
        return (Parse(output), null);
    }

    internal static List<Update> Parse(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(l => l.Contains('\r') ? l[(l.LastIndexOf('\r') + 1)..] : l).ToList(); // drop spinner redraws
        var sep = lines.FindIndex(l => l.Length > 20 && l.Trim().All(c => c == '-'));
        if (sep < 1) return [];
        var header = lines[sep - 1];
        var starts = Regex.Matches(header, @"\S+").Select(m => m.Index).ToList();
        if (starts.Count < 4) return [];
        var list = new List<Update>();
        foreach (var line in lines.Skip(sep + 1))
        {
            if (string.IsNullOrWhiteSpace(line)) break;
            if (line.Length <= starts[3]) continue; // summary lines ("7 aggiornamenti disponibili."); still allows empty Source column
            string Col(int i) => i >= starts.Count || starts[i] >= line.Length ? "" : line.Substring(starts[i], Math.Min(line.Length, i + 1 < starts.Count ? starts[i + 1] : line.Length) - starts[i]).Trim();
            var id = Col(1);
            var cur = Col(2);
            var avail = Col(3);
            if (id.Length == 0 || id.Contains(' ') || avail.Length == 0) continue;
            list.Add(new Update(Col(0), id, cur, avail));
        }
        return list;
    }

    /// Upgrades one package silently. Installers that need admin rights show a UAC prompt on the PC.
    public static async Task<(bool Ok, string Log)> Upgrade(string id, CancellationToken ct)
    {
        if (!Regex.IsMatch(id ?? "", @"^[A-Za-z0-9][\w.\-+]{0,127}\z")) return (false, "Invalid ID"); // null or leading '-' / trailing '\n'
        await Busy.WaitAsync(ct);
        try
        {
            var (code, output) = await Run(["upgrade", "--id", id!, "--exact", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"], ct, TimeSpan.FromMinutes(30));
            return (code == 0, Tail(output));
        }
        finally { Busy.Release(); }
    }

    static string Tail(string s)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n').Select(l => l.Contains('\r') ? l[(l.LastIndexOf('\r') + 1)..] : l).Where(l => l.Trim().Length > 2).ToList();
        return string.Join("\n", lines.TakeLast(6));
    }

    static async Task<(int? Code, string Output)> Run(string[] args, CancellationToken ct, TimeSpan timeout)
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
        if (!File.Exists(exe)) exe = "winget.exe";
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(psi)!; }
        catch (System.ComponentModel.Win32Exception) { return (null, ""); }
        using (p)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            var outTask = p.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = p.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await p.WaitForExitAsync(cts.Token);
                return (p.ExitCode, await outTask + await errTask);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                _ = outTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                _ = errTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                return (ct.IsCancellationRequested ? -2 : -1, ct.IsCancellationRequested ? "Cancelled" : "Timed out");
            }
        }
    }
}

/// Programs that start with Windows (read-only): Run keys, Startup folders, logon tasks, with the Task Manager enabled/disabled state.
public static class StartupItems
{
    public sealed record Item(string Name, string Command, string Source, bool Enabled);

    public static List<Item> List()
    {
        var list = new List<Item>();
        foreach (var (hive, view, label) in new[] { (RegistryHive.CurrentUser, RegistryView.Default, "Registry (user)"), (RegistryHive.LocalMachine, RegistryView.Registry64, "Registry (all users)"), (RegistryHive.LocalMachine, RegistryView.Registry32, "Registry (all users, 32-bit)") })
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var run = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");
            // Windows Task Manager stores StartupApproved\Run32 in the 64-bit HKLM hive, not under WOW6432Node.
            using var approvedBase = view == RegistryView.Registry32 ? RegistryKey.OpenBaseKey(hive, RegistryView.Registry64) : null;
            using var approved = (approvedBase ?? b).OpenSubKey(view == RegistryView.Registry32 ? @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32" : @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            if (run is null) continue;
            foreach (var n in run.GetValueNames())
                if (run.GetValue(n) is string cmd) list.Add(new Item(n, cmd, label, Enabled(approved, n)));
        }
        foreach (var (folder, hive, label) in new[] { (Environment.SpecialFolder.Startup, RegistryHive.CurrentUser, "Startup folder (user)"), (Environment.SpecialFolder.CommonStartup, RegistryHive.LocalMachine, "Startup folder (all users)") })
        {
            var dir = Environment.GetFolderPath(folder);
            if (!Directory.Exists(dir)) continue;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var approved = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    list.Add(new Item(Path.GetFileNameWithoutExtension(f), f, label, Enabled(approved, Path.GetFileName(f))));
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        }
        list.AddRange(LogonTasks());
        return list.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // StartupApproved: first byte even (0x02/0x06) = enabled, odd (0x03/0x07) = disabled in Task Manager; missing = enabled
    static bool Enabled(RegistryKey? approved, string name) => approved?.GetValue(name) is not byte[] { Length: > 0 } v || (v[0] & 1) == 0;

    static void ReleaseCom(object? o)
    {
        if (o is not null && System.Runtime.InteropServices.Marshal.IsComObject(o))
            try { System.Runtime.InteropServices.Marshal.ReleaseComObject(o); } catch { }
    }

    static List<Item> LogonTasks()
    {
        var list = new List<Item>();
        var t = new Thread(() =>
        {
            object? svcObj = null;
            try
            {
                svcObj = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
                dynamic svc = svcObj;
                svc.Connect();
                void Walk(dynamic folder)
                {
                    try
                    {
                        if (((string)folder.Path).StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) return; // Windows' own tasks
                        dynamic tasks = folder.GetTasks(1 /* include hidden */);
                        try
                        {
                            foreach (dynamic task in tasks)
                            {
                                dynamic? def = null, triggers = null, actions = null;
                                try
                                {
                                    def = task.Definition;
                                    triggers = def.Triggers;
                                    var logon = false;
                                    foreach (dynamic trig in triggers)
                                    {
                                        try { if ((int)trig.Type == 9 /* TASK_TRIGGER_LOGON */) logon = true; }
                                        finally { ReleaseCom(trig); }
                                    }
                                    if (!logon) continue;
                                    var cmd = "";
                                    actions = def.Actions;
                                    foreach (dynamic a in actions)
                                    {
                                        try { if ((int)a.Type == 0) { cmd = $"{a.Path} {a.Arguments}".Trim(); break; } }
                                        finally { ReleaseCom(a); }
                                    }
                                    list.Add(new Item((string)task.Name, cmd, "Task Scheduler (at sign-in)", (bool)task.Enabled));
                                }
                                catch { }
                                finally { ReleaseCom(actions); ReleaseCom(triggers); ReleaseCom(def); ReleaseCom(task); }
                            }
                        }
                        finally { ReleaseCom(tasks); }
                        dynamic subs = folder.GetFolders(0);
                        try
                        {
                            foreach (dynamic sub in subs) Walk(sub);
                        }
                        finally { ReleaseCom(subs); }
                    }
                    finally { ReleaseCom(folder); }
                }
                Walk(svc.GetFolder("\\"));
            }
            catch { }
            finally { ReleaseCom(svcObj); }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return t.Join(15000) ? list : []; // still running: the thread keeps adding to `list`
    }
}
