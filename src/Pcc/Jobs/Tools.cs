using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Jobs;

/// Maintenance shortcuts. System side (service): Windows temp, antivirus, Defender scans, GPU driver.
/// User side (helper): user temp, shader caches, GPU vendor app, custom actions.
public static class ToolsApi
{
    sealed record Target(string Title, string Description, Func<IEnumerable<string>> Folders, TimeSpan MinAge, string Pattern = "*")
    {
        /// Targets that are not plain folders (the recycle bin): their own preview and cleanup.
        public Func<(int Files, long Bytes)>? Preview { get; init; }
        public Func<string>? Clean { get; init; }
    }

    static string Local(params string[] p) => Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), .. p]);
    static string Win(params string[] p) => Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.Windows), .. p]);
    static string ProgramData(params string[] p) => Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), .. p]);

    static readonly Dictionary<string, Target> SystemTargets = new()
    {
        ["wintemp"] = new("File temporanei di Windows", "C:\\Windows\\Temp, file più vecchi di un giorno", () => [Win("Temp")], TimeSpan.FromDays(1)),
        // a week old: an update being installed right now still has its files
        ["wudownload"] = new("Download di Windows Update", "Pacchetti già scaricati e più vecchi di una settimana", () => [Win("SoftwareDistribution", "Download")], TimeSpan.FromDays(7)),
        ["delivery"] = new("Cache di Ottimizzazione recapito", "Copie degli aggiornamenti condivise con altri PC", () => [Win("ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache")], TimeSpan.FromDays(1)),
        ["crash"] = new("Rapporti errori e dump", "Segnalazioni di Windows e file di arresto anomalo più vecchi di una settimana", () =>
            [ProgramData("Microsoft", "Windows", "WER", "ReportArchive"), ProgramData("Microsoft", "Windows", "WER", "ReportQueue"), Win("Minidump"), Win("LiveKernelReports")], TimeSpan.FromDays(7)),
    };

    static readonly Dictionary<string, Target> UserTargets = new()
    {
        ["temp"] = new("File temporanei dell'utente", "Cartella %TEMP%, file più vecchi di un giorno", () => [Path.GetTempPath()], TimeSpan.FromDays(1)),
        // shader caches are rebuilt by the driver: games may stutter briefly the first time after cleaning
        ["shaders"] = new("Cache degli shader", "DirectX, NVIDIA e AMD: si ricrea da sola, i giochi possono scattare la prima volta", () =>
            [Local("D3DSCache"), Local("NVIDIA", "DXCache"), Local("NVIDIA", "GLCache"), Local("NVIDIA Corporation", "NV_Cache"),
             Local("AMD", "DxCache"), Local("AMD", "DxcCache"), Local("AMD", "VkCache"), Local("AMD", "GLCache")], TimeSpan.Zero),
        ["thumbs"] = new("Cache delle miniature", "Anteprime di Esplora file: si ricreano quando apri le cartelle", () => [Local("Microsoft", "Windows", "Explorer")], TimeSpan.Zero, "thumbcache_*.db"),
        ["recycle"] = new("Cestino", "Svuota il Cestino di tutte le unità", () => [], TimeSpan.Zero) { Preview = RecycleBin.Query, Clean = RecycleBin.Empty },
    };

    public record ActionReq(string Name, string File, string? Args);
    public record RunReq(string? Input);
    public record ScanReq(string Type);

    public static void MapSystem(WebApplication app)
    {
        var runner = app.Services.GetRequiredService<Runner>();
        MapJobs(app, runner, "/api/jobs");
        MapCleanup(app, runner, "/api/tools/cleanup", SystemTargets);

        app.MapGet("/api/tools", () => new { antivirus = Antivirus(), defender = MpCmdRun() is not null, gpus = Gpus() });
        WindowsUpdate.Map(app);
        // removes superseded Windows components (what Disk Cleanup calls "Windows Update cleanup")
        app.MapPost("/api/tools/components", () => Results.Ok(new { id = runner.StartProcess("dism", "Pulizia dei componenti di Windows",
            new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "dism.exe")) { ArgumentList = { "/Online", "/Cleanup-Image", "/StartComponentCleanup" } }).Id }));
        app.MapPost("/api/tools/defender", (ScanReq r) =>
        {
            if (MpCmdRun() is not { } exe) return Results.NotFound(new { error = "Microsoft Defender non è presente" });
            var type = r.Type == "full" ? "2" : "1";
            var job = runner.StartProcess("defender", r.Type == "full" ? "Analisi completa di Microsoft Defender" : "Analisi rapida di Microsoft Defender",
                new ProcessStartInfo(exe) { ArgumentList = { "-Scan", "-ScanType", type } });
            return Results.Ok(new { id = job.Id });
        });
    }

    public static void MapUser(WebApplication app)
    {
        var runner = app.Services.GetRequiredService<Runner>();
        var db = app.Services.GetRequiredService<Db>();
        MapJobs(app, runner, "/api/u/jobs");
        MapCleanup(app, runner, "/api/u/tools/cleanup", UserTargets);

        app.MapGet("/api/u/tools", () => new
        {
            vendorApps = Apps.Launcher.List().Where(a => Regex.IsMatch(a.Name, @"^(NVIDIA app|GeForce Experience|NVIDIA Control Panel|Pannello di controllo NVIDIA|AMD Software|Radeon|Intel.*(Graphics|Arc))", RegexOptions.IgnoreCase)),
        });

        // NVIDIA App straight on its Drivers page: the app downloads and installs; we never fetch drivers ourselves.
        var events = app.Services.GetRequiredService<Events>();
        app.MapPost("/api/u/tools/nvidia-drivers", () =>
        {
            using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"nvidiaapp\shell\open\command");
            var exe = key?.GetValue("") is string cmd && Regex.Match(cmd, "^\"([^\"]+)\"") is { Success: true } m && File.Exists(m.Groups[1].Value) ? m.Groups[1].Value : null;
            if (exe is null) return new { installed = false, opened = (string?)null };
            string? opened = null;
            // shortcut: the deep link is undocumented (seen in the app's own routes); if NVIDIA changes it the app opens on its home page
            // its own folder as working directory: the app (CEF) writes a debug.log there
            var dir = Path.GetDirectoryName(exe);
            try { Process.Start(new ProcessStartInfo("nvidiaapp://route/#nvapp/drivers") { UseShellExecute = true, WorkingDirectory = dir }); opened = "drivers"; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir }); opened = "app"; } catch (System.ComponentModel.Win32Exception) { }
            }
            events.Add("info", "tools", opened switch { "drivers" => "NVIDIA App aperta su Driver", "app" => "NVIDIA App aperta", _ => "NVIDIA App non avviata" });
            return new { installed = true, opened };
        });

        // Custom actions: a program and its arguments; "{input}" in the arguments is replaced by text typed when running it.
        app.MapGet("/api/u/actions", () => db.Query("select id,name,file,args from actions order by name", r => new { id = r.GetInt64(0), name = r.GetString(1), file = r.GetString(2), args = r.GetString(3) }));
        app.MapPost("/api/u/actions", (ActionReq r) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.File)) return Results.BadRequest(new { error = "Nome e programma sono obbligatori" });
            var id = db.Scalar("insert into actions(name,file,args) values($n,$f,$a) returning id", ("$n", r.Name.Trim()), ("$f", r.File.Trim()), ("$a", r.Args?.Trim() ?? ""));
            return Results.Ok(new { id });
        }).RequireConfirm(); // it runs arbitrary programs: adding one needs the password
        app.MapDelete("/api/u/actions/{id:long}", (long id) => { db.Exec("delete from actions where id=$id", ("$id", id)); return Results.Ok(); });
        app.MapPost("/api/u/actions/{id:long}/run", (long id, RunReq r) =>
        {
            var a = db.Query("select name,file,args from actions where id=$id", x => (Name: x.GetString(0), File: x.GetString(1), Args: x.GetString(2)), ("$id", id)).FirstOrDefault();
            if (a.Name is null) return Results.NotFound(new { error = "Azione non trovata" });
            var psi = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(a.File));
            foreach (var arg in SplitArgs(a.Args)) psi.ArgumentList.Add(arg == "{input}" ? r.Input ?? "" : arg.Replace("{input}", r.Input ?? ""));
            psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Results.Ok(new { id = runner.StartProcess("action", a.Name, psi).Id });
        });
    }

    static void MapJobs(WebApplication app, Runner runner, string prefix)
    {
        app.MapGet(prefix, () => runner.List());
        app.MapGet(prefix + "/{id:long}", (long id) => runner.Get(id) is { } j ? Results.Ok(j) : Results.NotFound());
        app.MapPost(prefix + "/{id:long}/stop", (long id) => runner.Stop(id) ? Results.Ok() : Results.NotFound(new { error = "L'attività è già terminata" }));
        app.MapDelete(prefix, () => { runner.Clear(); return Results.Ok(); });
    }

    static void MapCleanup(WebApplication app, Runner runner, string prefix, Dictionary<string, Target> targets)
    {
        app.MapGet(prefix, () => targets.Select(t => new { id = t.Key, title = t.Value.Title, description = t.Value.Description }));
        // preview: what would be removed, without touching anything
        app.MapGet(prefix + "/{id}", (string id) =>
        {
            if (!targets.TryGetValue(id, out var t)) return Results.NotFound();
            var (files, bytes) = t.Preview?.Invoke() ?? Scan(t).Aggregate((0, 0L), (acc, f) => (acc.Item1 + 1, acc.Item2 + f.Length));
            return Results.Ok(new { files, bytes });
        });
        app.MapPost(prefix + "/{id}", (string id) => Clean(id));
        // targets with their own cleanup (the recycle bin) cannot be undone: the literal route wins over {id} and asks for the password
        foreach (var id in targets.Where(t => t.Value.Clean is not null).Select(t => t.Key))
            app.MapPost(prefix + "/" + id, () => Clean(id)).RequireConfirm();

        IResult Clean(string id)
        {
            if (!targets.TryGetValue(id, out var t)) return Results.NotFound();
            var job = runner.Start("cleanup", "Pulizia: " + t.Title, (job, ct) =>
            {
                if (t.Clean is { } clean) { job.Line(clean()); return Task.FromResult(0); }
                long freed = 0; int removed = 0, skipped = 0;
                foreach (var dir in t.Folders().Where(Directory.Exists)) job.Line("Cartella " + dir);
                foreach (var f in Scan(t))
                {
                    ct.ThrowIfCancellationRequested();
                    try { var len = f.Length; f.Delete(); freed += len; removed++; }
                    catch { skipped++; } // in use or protected: left alone
                }
                foreach (var dir in t.Folders().Where(Directory.Exists))
                    foreach (var d in SafeDirs(dir).OrderByDescending(d => d.Length))
                        try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
                job.Line($"Eliminati {removed} file, liberati {Size(freed)}" + (skipped > 0 ? $"; {skipped} file in uso o protetti lasciati al loro posto" : ""));
                return Task.FromResult(0);
            });
            return Results.Ok(new { id = job.Id });
        }
    }

    static IEnumerable<FileInfo> Scan(Target t)
    {
        var cutoff = DateTime.UtcNow - t.MinAge;
        var opts = new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var dir in t.Folders().Where(Directory.Exists))
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles(t.Pattern, opts))
                if (f.LastWriteTimeUtc < cutoff && f.LastAccessTimeUtc < cutoff) yield return f;
    }

    static IEnumerable<string> SafeDirs(string root) =>
        Directory.EnumerateDirectories(root, "*", new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });

    static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0} MB" : $"{b / 1024} KB";

    /// Antivirus registered with Windows Security Center (third-party ones are only reported, not driven).
    static object Antivirus()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\SecurityCenter2", "select displayName, productState from AntiVirusProduct");
            return s.Get().Cast<ManagementObject>().Select(o =>
            {
                var state = Convert.ToInt32(o["productState"]);
                return new { name = (string)o["displayName"], active = ((state >> 12) & 0xF) == 1, upToDate = ((state >> 4) & 0xF) == 0 };
            }).ToList();
        }
        catch { return Array.Empty<object>(); }
    }

    static string? MpCmdRun()
    {
        var platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform");
        if (Directory.Exists(platform))
            foreach (var d in Directory.GetDirectories(platform).OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : new Version()))
                if (File.Exists(Path.Combine(d, "MpCmdRun.exe"))) return Path.Combine(d, "MpCmdRun.exe");
        var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
        return File.Exists(legacy) ? legacy : null;
    }

    static object Gpus()
    {
        try
        {
            using var s = new ManagementObjectSearcher("select Name, DriverVersion, DriverDate from Win32_VideoController");
            return s.Get().Cast<ManagementObject>().Select(o => new
            {
                name = (string)o["Name"],
                driver = NvidiaVersion((string)o["Name"], o["DriverVersion"] as string),
                date = o["DriverDate"] is string d && d.Length >= 8 ? $"{d[6..8]}/{d[4..6]}/{d[..4]}" : null,
            }).ToList();
        }
        catch { return Array.Empty<object>(); }
    }

    // NVIDIA's public version is the last 5 digits of the Windows one: 32.0.15.6094 → 560.94
    static string? NvidiaVersion(string name, string? v)
    {
        if (v is null || !name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return v;
        var digits = v.Replace(".", "");
        return digits.Length >= 5 ? $"{digits[^5..^2]}.{digits[^2..]} ({v})" : v;
    }

    /// Windows command-line splitting (quotes group words), used for custom action arguments.
    internal static List<string> SplitArgs(string s)
    {
        var list = new List<string>();
        var cur = new System.Text.StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in s)
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (char.IsWhiteSpace(c) && !quoted) { if (any) list.Add(cur.ToString()); cur.Clear(); any = false; }
            else { cur.Append(c); any = true; }
        }
        if (any) list.Add(cur.ToString());
        return list;
    }
}

/// Recycle bin of every drive, through the shell (the per-drive $Recycle.Bin folders hold other users' items too).
static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)] // 8-byte packing on x64 (shellapi.h)
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    public static (int, long) Query()
    {
        var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref i) == 0 ? ((int)i.i64NumItems, i.i64Size) : (0, 0);
    }

    public static string Empty()
    {
        var (n, bytes) = Query();
        if (n == 0) return "Il Cestino è già vuoto.";
        var hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); // no confirmation, no progress, no sound
        return hr == 0 ? $"Cestino svuotato: {n} elementi, {bytes / (1 << 20)} MB" : $"Il Cestino non è stato svuotato (errore 0x{hr:X8})";
    }
}
