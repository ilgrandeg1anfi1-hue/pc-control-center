using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Pcc.Core;
using Pcc.Jobs;

namespace Pcc.Apps;

/// App updates through winget, run as the user.
/// shortcut: parses winget's text table (column positions from the header); move to the WinGet COM API if the format changes.
public static class Winget
{
    public sealed record Update(string Name, string Id, string Version, string Available);
    public sealed record ScheduleConfig(
        bool Enabled = false,
        int DayOfWeek = 0,
        int Hour = 3,
        List<string>? Allowlist = null,
        bool SkipRunning = true,
        long? LastRunAt = null,
        string? LastStatus = null);

    public const string ScheduleDbKey = "winget_schedule";
    static readonly Regex PackageIdRegex = new(@"^[A-Za-z0-9][\w.\-+]{0,127}\z", RegexOptions.Compiled);
    static readonly SemaphoreSlim Busy = new(1, 1);
    static int _scheduledRunning;

    public static bool IsValidPackageId(string? id) => id is not null && PackageIdRegex.IsMatch(id);

    public static ScheduleConfig NormalizeSchedule(ScheduleConfig? cfg)
    {
        cfg ??= new ScheduleConfig();
        var list = (cfg.Allowlist ?? [])
            .Select(s => s?.Trim() ?? "")
            .Where(IsValidPackageId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .ToList();
        return new ScheduleConfig(
            Enabled: cfg.Enabled,
            DayOfWeek: Math.Clamp(cfg.DayOfWeek, 0, 6),
            Hour: Math.Clamp(cfg.Hour, 0, 23),
            Allowlist: list,
            SkipRunning: cfg.SkipRunning,
            LastRunAt: cfg.LastRunAt,
            LastStatus: cfg.LastStatus);
    }

    public static ScheduleConfig LoadSchedule(Db db)
    {
        var raw = db.Get(ScheduleDbKey);
        if (string.IsNullOrWhiteSpace(raw)) return NormalizeSchedule(null);
        try { return NormalizeSchedule(JsonSerializer.Deserialize<ScheduleConfig>(raw, Hub.Json)); }
        catch (JsonException) { return NormalizeSchedule(null); }
    }

    public static ScheduleConfig SaveSchedule(Db db, ScheduleConfig cfg)
    {
        var norm = NormalizeSchedule(cfg);
        db.Set(ScheduleDbKey, JsonSerializer.Serialize(norm, Hub.Json));
        return norm;
    }

    public static bool IsScheduleDue(ScheduleConfig cfg, DateTime localNow)
    {
        if (!cfg.Enabled || cfg.Allowlist is not { Count: > 0 }) return false;
        if ((int)localNow.DayOfWeek != cfg.DayOfWeek || localNow.Hour != cfg.Hour) return false;
        if (cfg.LastRunAt is not { } lastMs || lastMs <= 0) return true;
        var elapsed = localNow.ToUniversalTime() - DateTimeOffset.FromUnixTimeMilliseconds(lastMs).UtcDateTime;
        return elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromDays(6); // a last run in the future: the clock was moved back
    }

    /// Best-effort check whether an allowlisted package currently has a running process.
    public static bool IsPackageRunning(string packageId, IEnumerable<string> runningProcessNames)
    {
        var seg = packageId.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? packageId;
        var cleanSeg = Regex.Replace(seg, @"[^A-Za-z0-9]", "").ToLowerInvariant();
        if (cleanSeg.Length == 0) return false;
        foreach (var raw in runningProcessNames)
        {
            var proc = Regex.Replace(raw ?? "", @"[^A-Za-z0-9]", "").ToLowerInvariant();
            if (proc.Length == 0) continue;
            if (proc == cleanSeg) return true;
            if (cleanSeg.Length >= 4 && (proc.Contains(cleanSeg, StringComparison.Ordinal) || (proc.Length >= 4 && cleanSeg.Contains(proc, StringComparison.Ordinal))))
                return true;
        }
        return false;
    }

    public static HashSet<string> CurrentProcessNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { set.Add(p.ProcessName); } catch { }
        return set;
    }

    public static async Task<(int Updated, int Skipped, int Failed, List<string> Lines)> UpgradeAllowlistedAsync(
        IReadOnlyCollection<string> allowlist, bool skipRunning, Action<string>? logLine, CancellationToken ct)
    {
        var lines = new List<string>();
        void Emit(string msg) { lines.Add(msg); logLine?.Invoke(msg); }

        var allowed = allowlist.Where(IsValidPackageId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (allowed.Count == 0)
        {
            Emit("Allowlist is empty; nothing to update.");
            return (0, 0, 0, lines);
        }

        var (available, err) = await Updates(ct);
        if (err is not null || available is null)
        {
            Emit($"Winget check failed: {err ?? "unknown error"}");
            return (0, 0, 1, lines);
        }

        var targets = available.Where(u => allowed.Contains(u.Id)).ToList();
        if (targets.Count == 0)
        {
            Emit("All allowlisted packages are up to date.");
            return (0, 0, 0, lines);
        }

        var running = skipRunning ? CurrentProcessNames() : [];
        int updated = 0, skipped = 0, failed = 0;
        foreach (var pkg in targets)
        {
            ct.ThrowIfCancellationRequested();
            if (skipRunning && IsPackageRunning(pkg.Id, running))
            {
                skipped++;
                Emit($"Skipped {pkg.Id} ({pkg.Version} -> {pkg.Available}): process is running.");
                continue;
            }
            Emit($"Updating {pkg.Id} ({pkg.Version} -> {pkg.Available})...");
            var (ok, outLog) = await Upgrade(pkg.Id, ct);
            if (ok)
            {
                updated++;
                Emit($"Updated {pkg.Id} successfully.");
            }
            else
            {
                failed++;
                Emit($"Failed to update {pkg.Id}: {outLog}");
            }
        }
        return (updated, skipped, failed, lines);
    }

    /// The user's settings; when it last ran is known only here, and losing it would run the updates twice.
    public static ScheduleConfig SaveSettings(Db db, ScheduleConfig cfg)
    {
        var cur = LoadSchedule(db);
        return SaveSchedule(db, cfg with { LastRunAt = cur.LastRunAt, LastStatus = cur.LastStatus });
    }

    public static ScheduleConfig UpdateScheduleStatus(Db db, long lastRunAt, string status)
    {
        var latest = LoadSchedule(db);
        return SaveSchedule(db, latest with { LastRunAt = lastRunAt, LastStatus = status });
    }

    public static Runner.Job? StartScheduledJob(Db db, Runner runner, Events events, ScheduleConfig cfg, bool manual)
    {
        if (Interlocked.CompareExchange(ref _scheduledRunning, 1, 0) != 0) return null;
        var title = manual ? "Winget allowlisted updates" : "Scheduled Winget updates";
        var allowlist = (cfg.Allowlist ?? []).ToList();
        var skipRunning = cfg.SkipRunning;
        try
        {
            return runner.Start("winget_schedule", title, async (job, ct) =>
            {
                try
                {
                    var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    UpdateScheduleStatus(db, nowMs, "started"); // before the work: a job stopped by the user must not start again half an hour later
                    var (updated, skipped, failed, _) = await UpgradeAllowlistedAsync(allowlist, skipRunning, job.Line, ct);
                    var status = failed > 0 ? $"failed ({updated} updated, {skipped} skipped, {failed} failed)" : $"ok ({updated} updated, {skipped} skipped)";
                    UpdateScheduleStatus(db, nowMs, status);
                    events.Add(failed > 0 ? "warn" : "info", "apps", failed > 0 ? (EventText)$"Winget batch update: {updated} updated, {skipped} skipped, {failed} failed" : $"Winget batch update: {updated} updated, {skipped} skipped");
                    return failed == 0 ? 0 : 1;
                }
                finally
                {
                    Interlocked.Exchange(ref _scheduledRunning, 0);
                }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _scheduledRunning, 0);
            throw;
        }
    }

    public static async Task<(List<Update>? Updates, string? Error)> Updates(CancellationToken ct)
    {
        var (code, output) = await Run(["upgrade", "--accept-source-agreements", "--disable-interactivity"], ct, TimeSpan.FromMinutes(3));
        if (code is null) return (null, "winget is not installed (App Installer from the Microsoft Store).");
        if (code == -2) throw new OperationCanceledException(ct);
        if (code == -1) return (null, "winget did not respond within 3 minutes: try again later."); // not "everything up to date"
        return Listed(code.Value, output);
    }

    /// An error prints no table, as when there is nothing to update: only the exit code tells them apart.
    internal static (List<Update>? Updates, string? Error) Listed(int code, string output)
    {
        var list = Parse(output);
        return list.Count > 0 || code is 0 or unchecked((int)0x8A150014) /* nothing found */ or unchecked((int)0x8A15002B) /* nothing newer */
            ? (list, null) : (null, "winget could not check for updates: try again later.");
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
    public static Task<(bool Ok, string Log)> Upgrade(string id, CancellationToken ct) => Get("upgrade", id, ct);
    public static Task<(bool Ok, string Log)> Install(string id, CancellationToken ct) => Get("install", id, ct);

    static async Task<(bool Ok, string Log)> Get(string verb, string id, CancellationToken ct)
    {
        if (!IsValidPackageId(id)) return (false, "Invalid ID"); // null or leading '-' / trailing '\n'
        await Busy.WaitAsync(ct);
        try
        {
            var (code, output) = await Run([verb, "--id", id!, "--exact", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"], ct, TimeSpan.FromMinutes(30));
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
                return (p.ExitCode, await Proc.Drain(outTask) + await Proc.Drain(errTask));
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

/// Background weekly scheduler for opt-in allowlisted winget updates (runs in the user helper).
public sealed class WingetScheduler(Db db, Runner runner, Events events, Mode mode, ILogger<WingetScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), ct);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
            do
            {
                try
                {
                    if (mode.Paused) continue;
                    var cfg = Winget.LoadSchedule(db);
                    if (Winget.IsScheduleDue(cfg, DateTime.Now))
                        Winget.StartScheduledJob(db, runner, events, cfg, manual: false);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "winget scheduler"); }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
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
