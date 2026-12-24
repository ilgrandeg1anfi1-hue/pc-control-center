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
        ["wintemp"] = new("Windows temporary files", "C:\\Windows\\Temp, files older than one day", () => [Win("Temp")], TimeSpan.FromDays(1)),
        // a week old: an update being installed right now still has its files
        ["wudownload"] = new("Windows Update downloads", "Downloaded packages older than one week", () => [Win("SoftwareDistribution", "Download")], TimeSpan.FromDays(7)),
        ["delivery"] = new("Delivery Optimization cache", "Update copies shared with other PCs", () => [Win("ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache")], TimeSpan.FromDays(1)),
        ["crash"] = new("Error reports and dumps", "Windows error reports and crash dumps older than one week", () =>
            [ProgramData("Microsoft", "Windows", "WER", "ReportArchive"), ProgramData("Microsoft", "Windows", "WER", "ReportQueue"), Win("Minidump"), Win("LiveKernelReports")], TimeSpan.FromDays(7)),
    };

    static readonly Dictionary<string, Target> UserTargets = new()
    {
        ["temp"] = new("User temporary files", "%TEMP% folder, files older than one day", () => [Path.GetTempPath()], TimeSpan.FromDays(1)),
        // shader caches are rebuilt by the driver: games may stutter briefly the first time after cleaning
        ["shaders"] = new("Shader cache", "DirectX, NVIDIA and AMD: rebuilt automatically, games may stutter the first time", () =>
            [Local("D3DSCache"), Local("NVIDIA", "DXCache"), Local("NVIDIA", "GLCache"), Local("NVIDIA Corporation", "NV_Cache"),
             Local("AMD", "DxCache"), Local("AMD", "DxcCache"), Local("AMD", "VkCache"), Local("AMD", "GLCache")], TimeSpan.Zero),
        ["thumbs"] = new("Thumbnail cache", "File Explorer previews: rebuilt when you open folders", () => [Local("Microsoft", "Windows", "Explorer")], TimeSpan.Zero, "thumbcache_*.db"),
        ["recycle"] = new("Recycle Bin", "Empty the Recycle Bin on all drives", () => [], TimeSpan.Zero) { Preview = RecycleBin.Query, Clean = RecycleBin.Empty },
    };

    public record ActionReq(string Name, string? File = null, string? Args = null, string? Icon = null, string? Category = null, string? Kind = null, System.Text.Json.Nodes.JsonObject? Config = null, string? Description = null);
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
        app.MapPost("/api/tools/components", () => Results.Ok(new { id = runner.StartProcess("dism", "Windows component cleanup",
            new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "dism.exe")) { ArgumentList = { "/Online", "/Cleanup-Image", "/StartComponentCleanup" } }).Id })).RequireConfirm(); // irreversible: superseded updates can no longer be uninstalled
        app.MapPost("/api/tools/defender", (ScanReq r) =>
        {
            if (MpCmdRun() is not { } exe) return Results.NotFound(new { error = "Microsoft Defender is not available" });
            var type = r.Type == "full" ? "2" : "1";
            var job = runner.StartProcess("defender", r.Type == "full" ? "Full Microsoft Defender scan" : "Quick Microsoft Defender scan",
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
            try { using var p = Process.Start(new ProcessStartInfo("nvidiaapp://route/#nvapp/drivers") { UseShellExecute = true, WorkingDirectory = dir }); opened = "drivers"; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                try { using var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir }); opened = "app"; } catch (System.ComponentModel.Win32Exception) { }
            }
            events.Add("info", "tools", opened switch { "drivers" => "NVIDIA App opened on Drivers", "app" => "NVIDIA App opened", _ => "NVIDIA App not started" });
            return new { installed = true, opened };
        });

        // Custom actions: friendly presets (open_url, open_folder, launch_app, volume, media) or a program & arguments with optional "{input}".
        var validActionKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "program", "open_url", "open_folder", "launch_app", "volume", "media" };
        var validCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "general", "gaming", "work", "media", "web", "system" };
        static System.Text.Json.Nodes.JsonObject ParseConfig(string json)
        {
            try { return System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ?? new(); }
            catch { return new(); }
        }
        (string? Error, string Kind, string File, string Args, string Icon, string Category, string ConfigJson, string Desc) ValidateAction(ActionReq r)
        {
            if (string.IsNullOrWhiteSpace(r.Name)) return ("Give the action a name", "", "", "", "", "", "", "");
            var kind = string.IsNullOrWhiteSpace(r.Kind) ? "program" : r.Kind.Trim().ToLowerInvariant();
            if (!validActionKinds.Contains(kind)) return ("Unknown action type", "", "", "", "", "", "", "");
            var cat = !string.IsNullOrWhiteSpace(r.Category) && validCategories.Contains(r.Category.Trim()) ? r.Category.Trim().ToLowerInvariant() : "general";
            var icon = !string.IsNullOrWhiteSpace(r.Icon) && r.Icon.Trim().Length <= 32 ? r.Icon.Trim() : kind switch
            {
                "open_url" => "globe", "open_folder" => "folder", "launch_app" => "apps", "volume" => "volume", "media" => "play", _ => "terminal"
            };
            var desc = (r.Description ?? "").Trim();
            if (desc.Length > 200) desc = desc[..200];
            var cfg = r.Config ?? new System.Text.Json.Nodes.JsonObject();
            var file = (r.File ?? "").Trim();
            var args = (r.Args ?? "").Trim();

            if (kind == "program")
            {
                if (string.IsNullOrWhiteSpace(file)) return ("Name and program are required", "", "", "", "", "", "", "");
                if (file.IndexOfAny(['\r', '\n', '\0']) >= 0 || string.IsNullOrWhiteSpace(Environment.ExpandEnvironmentVariables(file)))
                    return ("Invalid program path", "", "", "", "", "", "", "");
            }
            else if (kind == "open_url")
            {
                var url = (cfg["url"]?.ToString() ?? file).Trim();
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    return ("Enter a valid web address starting with http:// or https://", "", "", "", "", "", "", "");
                cfg = new System.Text.Json.Nodes.JsonObject { ["url"] = uri.AbsoluteUri };
                file = uri.AbsoluteUri; args = "";
            }
            else if (kind == "open_folder")
            {
                var path = (cfg["path"]?.ToString() ?? file).Trim();
                var expanded = Environment.ExpandEnvironmentVariables(path);
                if (!Apps.AppsApi.IsSafeLocalFolderPath(expanded))
                    return ("Enter a valid local folder path", "", "", "", "", "", "", "");
                cfg = new System.Text.Json.Nodes.JsonObject { ["path"] = path };
                file = path; args = "";
            }
            else if (kind == "launch_app")
            {
                var appId = (cfg["appId"]?.ToString() ?? file).Trim();
                var appName = (cfg["appName"]?.ToString() ?? appId).Trim();
                if (string.IsNullOrWhiteSpace(appId)) return ("Choose an app to open", "", "", "", "", "", "", "");
                cfg = new System.Text.Json.Nodes.JsonObject { ["appId"] = appId, ["appName"] = appName };
                file = appId; args = "";
            }
            else if (kind == "volume")
            {
                int? level = int.TryParse(cfg["level"]?.ToString(), out var lv) ? Math.Clamp(lv, 0, 100) : null;
                bool? muted = bool.TryParse(cfg["muted"]?.ToString(), out var mu) ? mu : null;
                if (level is null && muted is null) return ("Choose a volume level or mute option", "", "", "", "", "", "", "");
                cfg = new System.Text.Json.Nodes.JsonObject();
                if (level is { } l) cfg["level"] = l;
                if (muted is { } m) cfg["muted"] = m;
                file = "volume"; args = "";
            }
            else if (kind == "media")
            {
                var act = (cfg["action"]?.ToString() ?? "toggle").Trim().ToLowerInvariant();
                if (act is not ("play" or "pause" or "toggle" or "next" or "prev")) return ("Invalid media action", "", "", "", "", "", "", "");
                cfg = new System.Text.Json.Nodes.JsonObject { ["action"] = act };
                file = "media"; args = act;
            }
            return (null, kind, file, args, icon, cat, cfg.ToJsonString(), desc);
        }

        app.MapGet("/api/u/actions", () => db.Query("select id,name,file,args,icon,category,kind,config,description from actions order by name", r => new
        {
            id = r.GetInt64(0), name = r.GetString(1), file = r.GetString(2), args = r.GetString(3),
            icon = r.GetString(4), category = r.GetString(5), kind = r.GetString(6), config = ParseConfig(r.GetString(7)), description = r.GetString(8),
        }));
        app.MapPost("/api/u/actions", (ActionReq r) =>
        {
            var v = ValidateAction(r);
            if (v.Error is not null) return Results.BadRequest(new { error = v.Error });
            var id = db.Scalar("insert into actions(name,file,args,icon,category,kind,config,description) values($n,$f,$a,$i,$c,$k,$cfg,$d) returning id",
                ("$n", r.Name.Trim()), ("$f", v.File), ("$a", v.Args), ("$i", v.Icon), ("$c", v.Category), ("$k", v.Kind), ("$cfg", v.ConfigJson), ("$d", v.Desc));
            return Results.Ok(new { id });
        }).RequireConfirm(); // it runs arbitrary programs: adding one needs the password
        app.MapPut("/api/u/actions/{id:long}", (long id, ActionReq r) =>
        {
            var v = ValidateAction(r);
            if (v.Error is not null) return Results.BadRequest(new { error = v.Error });
            if (db.Exec("update actions set name=$n,file=$f,args=$a,icon=$i,category=$c,kind=$k,config=$cfg,description=$d where id=$id",
                ("$n", r.Name.Trim()), ("$f", v.File), ("$a", v.Args), ("$i", v.Icon), ("$c", v.Category), ("$k", v.Kind), ("$cfg", v.ConfigJson), ("$d", v.Desc), ("$id", id)) == 0)
                return Results.NotFound(new { error = "Action not found" });
            return Results.Ok(new { id });
        }).RequireConfirm();
        app.MapDelete("/api/u/actions/{id:long}", (long id) => { db.Exec("delete from actions where id=$id", ("$id", id)); return Results.Ok(); }).RequireConfirm();
        var media = app.Services.GetRequiredService<Apps.Media>();
        app.MapPost("/api/u/actions/{id:long}/run", (long id, RunReq r) =>
        {
            var a = db.Query("select name,file,args,kind,config from actions where id=$id",
                x => (Name: x.GetString(0), File: x.GetString(1), Args: x.GetString(2), Kind: x.GetString(3), Config: ParseConfig(x.GetString(4))), ("$id", id)).FirstOrDefault();
            if (a.Name is null) return Results.NotFound(new { error = "Action not found" });

            if (a.Kind == "open_url")
            {
                var url = (a.Config["url"]?.ToString() ?? a.File).Trim();
                return Results.Ok(new
                {
                    id = runner.Start("action", a.Name, (job, _) =>
                    {
                        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                        { job.Line("Invalid web address"); return Task.FromResult(1); }
                        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                        job.Line("Opened " + uri.AbsoluteUri);
                        return Task.FromResult(0);
                    }).Id
                });
            }
            if (a.Kind == "open_folder")
            {
                var path = Environment.ExpandEnvironmentVariables((a.Config["path"]?.ToString() ?? a.File).Trim());
                return Results.Ok(new
                {
                    id = runner.Start("action", a.Name, (job, _) =>
                    {
                        if (!Apps.AppsApi.IsSafeLocalFolderPath(path)) { job.Line("Invalid local folder path: " + path); return Task.FromResult(1); }
                        if (!Directory.Exists(path)) { job.Line("Folder not found: " + path); return Task.FromResult(1); }
                        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { ArgumentList = { Path.GetFullPath(path) } })?.Dispose();
                        job.Line("Opened folder " + path);
                        return Task.FromResult(0);
                    }).Id
                });
            }
            if (a.Kind == "launch_app")
            {
                var appId = (a.Config["appId"]?.ToString() ?? a.File).Trim();
                var appName = (a.Config["appName"]?.ToString() ?? a.Name).Trim();
                return Results.Ok(new
                {
                    id = runner.Start("action", a.Name, (job, _) =>
                    {
                        if (!Apps.Launcher.Launch(appId)) { job.Line("App not found in the Start menu"); return Task.FromResult(1); }
                        job.Line("Opened " + appName);
                        return Task.FromResult(0);
                    }).Id
                });
            }
            if (a.Kind == "volume")
            {
                int? level = int.TryParse(a.Config["level"]?.ToString(), out var lv) ? Math.Clamp(lv, 0, 100) : null;
                bool? muted = bool.TryParse(a.Config["muted"]?.ToString(), out var mu) ? mu : null;
                return Results.Ok(new
                {
                    id = runner.Start("action", a.Name, (job, _) =>
                    {
                        var res = Apps.Context.Volume(new Apps.Context.VolumeReq(level, muted));
                        if (res is null) { job.Line("No audio device available"); return Task.FromResult(1); }
                        job.Line(muted == true ? "Audio muted" : level is { } l ? $"Volume set to {l}%" : "Audio unmuted");
                        return Task.FromResult(0);
                    }).Id
                });
            }
            if (a.Kind == "media")
            {
                var act = (a.Config["action"]?.ToString() ?? "toggle").Trim().ToLowerInvariant();
                return Results.Ok(new
                {
                    id = runner.Start("action", a.Name, async (job, _) =>
                    {
                        var err = await media.Control("", act, null);
                        if (err is not null) { job.Line(err); return 1; }
                        job.Line("Media command sent: " + act);
                        return 0;
                    }).Id
                });
            }

            var psi = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(a.File));
            foreach (var arg in SplitArgs(a.Args)) psi.ArgumentList.Add(arg == "{input}" ? r.Input ?? "" : arg.Replace("{input}", r.Input ?? ""));
            psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Results.Ok(new { id = runner.StartProcess("action", a.Name, psi).Id });
        }).RequireConfirm(); // runs a program, and {input} can be anything typed now (SECURITY.md: custom actions ask for the password)
    }

    internal static void MapJobs(WebApplication app, Runner runner, string prefix)
    {
        app.MapGet(prefix, () => runner.List());
        app.MapGet(prefix + "/{id:long}", (long id, HttpContext ctx) =>
            runner.IsTranscript(id) && !AuthApi.Caller(ctx).Confirmed ? Results.Json(new { error = "confirm" }, statusCode: 403)
            : runner.Get(id) is { } j ? Results.Ok(j) : Results.NotFound());
        app.MapPost(prefix + "/{id:long}/stop", (long id) => runner.Stop(id) ? Results.Ok() : Results.NotFound(new { error = "The task has already ended" }));
        app.MapDelete(prefix, () => { runner.Clear(); return Results.Ok(); });
    }

    static void MapCleanup(WebApplication app, Runner runner, string prefix, Dictionary<string, Target> targets)
    {
        app.MapGet(prefix, () => targets.Select(t => new { id = t.Key, title = t.Value.Title, description = t.Value.Description }));
        // preview: what would be removed, without touching anything (runs off the request thread and honours cancellation)
        app.MapGet(prefix + "/{id}", async (string id, CancellationToken ct) =>
        {
            if (!targets.TryGetValue(id, out var t)) return Results.NotFound();
            var (files, bytes) = await Task.Run(() => t.Preview?.Invoke() ?? Scan(t, ct).Aggregate((0, 0L), (acc, f) =>
            {
                ct.ThrowIfCancellationRequested();
                try { return (acc.Item1 + 1, acc.Item2 + f.Length); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return acc; } // vanished mid-scan
            }), ct);
            return Results.Ok(new { files, bytes });
        });
        app.MapPost(prefix + "/{id}", (string id) => Clean(id));
        // targets with their own cleanup (the recycle bin) cannot be undone: the literal route wins over {id} and asks for the password
        foreach (var id in targets.Where(t => t.Value.Clean is not null).Select(t => t.Key))
            app.MapPost(prefix + "/" + id, () => Clean(id)).RequireConfirm();

        IResult Clean(string id)
        {
            if (!targets.TryGetValue(id, out var t)) return Results.NotFound();
            var job = runner.Start("cleanup", "Cleanup: " + t.Title, (job, ct) =>
            {
                if (t.Clean is { } clean) { job.Line(clean()); return Task.FromResult(0); }
                long freed = 0; int removed = 0, skipped = 0;
                foreach (var dir in t.Folders().Where(Directory.Exists)) job.Line("Folder " + dir);
                var cutoff = DateTime.UtcNow - t.MinAge;
                foreach (var dir in t.Folders().Where(Directory.Exists))
                {
                    foreach (var f in Scan(t, dir, ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        long len;
                        try { len = f.Length; } catch (IOException) { continue; } // gone meanwhile
                        if (SafeDelete.Try(f.FullName, dir)) { freed += len; removed++; }
                        else skipped++; // in use or protected: left alone
                    }
                    if (t.Pattern == "*")
                        foreach (var d in SafeDirs(dir).OrderByDescending(d => d.Length))
                        {
                            ct.ThrowIfCancellationRequested();
                            try { if (Directory.GetLastWriteTimeUtc(d) >= cutoff) continue; } catch (IOException) { continue; }
                            SafeDelete.Try(d, dir); // only old empty directories can go
                        }
                }
                job.Line($"Deleted {removed} files, freed {Size(freed)}" + (skipped > 0 ? $"; {skipped} files in use or protected were left in place" : ""));
                return Task.FromResult(0);
            });
            return Results.Ok(new { id = job.Id });
        }
    }

    static IEnumerable<FileInfo> Scan(Target t, CancellationToken ct = default) => t.Folders().Where(Directory.Exists).SelectMany(dir => Scan(t, dir, ct));

    static IEnumerable<FileInfo> Scan(Target t, string dir, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow - t.MinAge;
        var opts = new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles(t.Pattern, opts))
        {
            ct.ThrowIfCancellationRequested();
            bool old;
            try { old = f.LastWriteTimeUtc < cutoff && f.LastAccessTimeUtc < cutoff; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (old) yield return f;
        }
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
            using var results = s.Get();
            var list = new List<object>();
            foreach (var o in results)
                using (o)
                {
                    var state = Convert.ToInt32(o["productState"]);
                    list.Add(new { name = (string)o["displayName"], active = ((state >> 12) & 0xF) == 1, upToDate = ((state >> 4) & 0xF) == 0 });
                }
            return list;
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
            using var results = s.Get();
            var list = new List<object>();
            foreach (var o in results)
                using (o)
                    list.Add(new
                    {
                        name = (string)o["Name"],
                        driver = NvidiaVersion((string)o["Name"], o["DriverVersion"] as string),
                        date = o["DriverDate"] is string d && d.Length >= 8 ? $"{d[6..8]}/{d[4..6]}/{d[..4]}" : null,
                    });
            return list;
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

/// Deletes a file or an empty folder only if it really is inside `root`. Any user can write in C:\Windows\Temp: one could swap a folder for a
/// link to somewhere else between the listing and the deletion, and the service (SYSTEM) would delete there. Checked on the open handle, so
/// what is deleted is what was checked.
static class SafeDelete
{
    public static bool Try(string path, string root)
    {
        using var r = Open(root, ReadAttributes, 0); // through links: the cleanup folder itself may be one (a %TEMP% moved elsewhere)
        using var h = Open(path, ReadAttributes | Delete, OpenReparsePoint);
        if (r.IsInvalid || h.IsInvalid || Where(r) is not { } top || Where(h) is not { } real || !real.StartsWith(top.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        uint ex = 1 | 2; // delete, at once as DeleteFile does (POSIX semantics); not on every file system
        byte plain = 1;
        return SetFileInformationByHandle(h, 21 /* FileDispositionInfoEx */, ref ex, 4) || SetFileInformationByHandle(h, 4 /* FileDispositionInfo */, ref plain, 1);
    }

    const uint Delete = 0x10000, ReadAttributes = 0x80, BackupSemantics = 0x2000000 /* folders too */, OpenReparsePoint = 0x200000;

    static Microsoft.Win32.SafeHandles.SafeFileHandle Open(string path, uint access, uint flags) =>
        CreateFile(@"\\?\" + Path.GetFullPath(path), access, 7 /* shared */, IntPtr.Zero, 3 /* existing */, BackupSemantics | flags, IntPtr.Zero);

    static string? Where(Microsoft.Win32.SafeHandles.SafeFileHandle h)
    {
        var b = System.Buffers.ArrayPool<char>.Shared.Rent(32768);
        try
        {
            var n = GetFinalPathNameByHandle(h, b, (uint)b.Length, 0);
            return n is 0 or > 32767 ? null : new string(b, 0, (int)n);
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(b); }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode)] static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, [Out] char[] path, uint size, uint flags);
    [DllImport("kernel32.dll")] static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, int kind, ref uint flags, uint size);
    [DllImport("kernel32.dll")] static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, int kind, ref byte delete, uint size);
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
        if (n == 0) return "The Recycle Bin is already empty.";
        var hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); // no confirmation, no progress, no sound
        if (hr != 0) throw new IOException($"The Recycle Bin was not emptied (error 0x{hr:X8})"); // the job ends as failed
        return $"Recycle Bin emptied: {n} items, {bytes / (1 << 20)} MB";
    }
}
