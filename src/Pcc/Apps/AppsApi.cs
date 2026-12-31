using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Apps;

/// User-helper routes: installed apps, launch, open windows, uninstall, winget updates, startup items, media, lock.
public static class AppsApi
{
    public record IdReq(string Id);
    public record WinReq(long Handle);
    public record WinShowReq(long Handle, string? Show);
    public record MediaReq(string? Id, string Action, double? Position);
    public record UrlReq(string? Url);
    public record CloseAppReq(string? Name);
    public record FolderReq(string? Path);

    public static void MapUser(WebApplication app)
    {
        var events = app.Services.GetRequiredService<Events>();
        var media = app.Services.GetRequiredService<Media>();

        app.MapGet("/api/u/apps", () => Installed.List());
        app.MapGet("/api/u/apps/start", () => Launcher.List());
        app.MapGet("/api/u/apps/icon", (string id, HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Launcher.Icon(id) is { } png ? Results.File(png, "image/png") : Results.NotFound();
        });
        app.MapPost("/api/u/apps/launch", (IdReq r) =>
        {
            if (!Launcher.Launch(r.Id)) return Results.NotFound(new { error = "App not found in the Start menu" });
            return Results.Ok();
        });
        app.MapPost("/api/u/apps/close", async (CloseAppReq r) =>
        {
            var raw = (r.Name ?? "").Trim();
            if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) raw = raw[..^4];
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 100) return Results.BadRequest(new { error = "Specify an application name" });
            if (Monitoring.Processes.IsCriticalName(raw)) return Results.BadRequest(new { error = "Cannot close a protected Windows system process" });
            var procs = System.Diagnostics.Process.GetProcessesByName(raw).Where(HeavyApps.Mine).ToArray();
            int closed;
            try { closed = await HeavyApps.End(procs, tree: false, force: false); } // not the game that Steam started
            finally { foreach (var p in procs) p.Dispose(); }
            if (closed > 0) events.Add("info", "apps", $"Closed application: {raw} ({closed})");
            if (closed < procs.Length) return Results.Conflict(new { error = "The app did not close: it may be asking to save", closed });
            return Results.Ok(new { closed });
        }).RequireConfirm(); // ends what has no window to ask
        app.MapPost("/api/u/apps/open-url", (UrlReq r) =>
        {
            var url = (r.Url ?? "").Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return Results.BadRequest(new { error = "Enter a valid web address starting with http:// or https://" });
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); return Results.Ok(); }
            catch (Exception e) { return Results.BadRequest(new { error = "Could not open website: " + e.Message }); }
        });
        app.MapPost("/api/u/apps/open-folder", (FolderReq r) =>
        {
            var p = Environment.ExpandEnvironmentVariables((r.Path ?? "").Trim());
            if (!IsSafeLocalFolderPath(p)) return Results.BadRequest(new { error = "Enter a valid local folder path" });
            if (!Directory.Exists(p)) return Results.NotFound(new { error = "Folder not found" });
            try
            {
                var full = Path.GetFullPath(p);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { ArgumentList = { full } })?.Dispose();
                return Results.Ok();
            }
            catch (Exception e) { return Results.BadRequest(new { error = "Could not open folder: " + e.Message }); }
        });
        app.MapPost("/api/u/away/close-apps", async () => new { closed = await HeavyApps.Close() }).RequireConfirm(); // unsaved work in them is lost
        app.MapPost("/api/u/apps/uninstall", async (IdReq r) =>
        {
            try
            {
                var name = Installed.List().FirstOrDefault(a => a.Id == r.Id)?.Name ?? r.Id;
                var error = await Installed.Uninstall(r.Id);
                if (error is not null) return Results.BadRequest(new { error });
                events.Add("warn", "apps", $"Uninstall started: {name}");
                return Results.Ok();
            }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            catch (Exception e) { return Results.BadRequest(new { error = "Uninstall not started: " + e.Message }); }
        }).RequireConfirm();

        app.MapGet("/api/u/apps/updates", async (CancellationToken ct) =>
        {
            var (list, error) = await Winget.Updates(ct);
            return error is null ? Results.Ok(list) : Results.BadRequest(new { error });
        });
        app.MapPost("/api/u/apps/updates", async (IdReq r) =>
        {
            // not tied to the request: the upgrade keeps going if the phone disconnects
            var (ok, log) = await Winget.Upgrade(r.Id, CancellationToken.None);
            events.Add(ok ? "info" : "warn", "apps", ok ? (EventText)$"Updated {r.Id}" : $"Update of {r.Id} failed");
            return ok ? Results.Ok(new { log }) : Results.BadRequest(new { error = "Update failed", log });
        }).RequireConfirm();
        app.MapPost("/api/u/display/extra/install", async () =>
        {
            var (ok, log) = await Winget.Install("Parsec.ParsecVDD", CancellationToken.None);
            events.Add(ok ? "info" : "warn", "apps", ok ? "Driver of the virtual screen installed" : "The driver of the virtual screen was not installed");
            return ok ? Results.Ok() : Results.BadRequest(new { error = "The driver of the virtual screen was not installed", log });
        }).RequireConfirm();
        app.MapGet("/api/u/apps/updates/schedule", (Core.Db db) => Winget.LoadSchedule(db));
        app.MapPut("/api/u/apps/updates/schedule", (Core.Db db, Winget.ScheduleConfig req) =>
        {
            var saved = Winget.SaveSettings(db, req);
            events.Add("info", "apps", saved.Enabled
                ? (EventText)$"Scheduled winget updates enabled (day {saved.DayOfWeek}, {saved.Hour:00}:00, {saved.Allowlist?.Count ?? 0} apps)"
                : "Scheduled winget updates disabled");
            return Results.Ok(saved);
        }).RequireConfirm();
        app.MapPost("/api/u/apps/updates/run-scheduled", (Core.Db db, Jobs.Runner runner) =>
        {
            var cfg = Winget.LoadSchedule(db);
            if (cfg.Allowlist is not { Count: > 0 }) return Results.BadRequest(new { error = "Allowlist is empty" });
            var job = Winget.StartScheduledJob(db, runner, events, cfg, manual: true);
            if (job is null) return Results.Conflict(new { error = "A scheduled winget update job is already running" });
            events.Add("info", "apps", $"Started allowlisted winget update job ({cfg.Allowlist.Count} apps)");
            return Results.Ok(new { id = job.Id });
        }).RequireConfirm();

        app.MapGet("/api/u/apps/startup", () => StartupItems.List());

        app.MapGet("/api/u/windows", () => OpenWindows.List());
        // the page adds the app's name to the address: a handle used again by another app is another picture
        app.MapGet("/api/u/windows/icon", (long handle, HttpContext ctx) =>
        {
            if (WindowApp.Icon(handle) is not { } png) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(png, "image/png");
        });
        app.MapPost("/api/u/windows/close", (WinReq r) => OpenWindows.Close(r.Handle) ? Results.Ok() : Results.NotFound());
        app.MapPost("/api/u/windows/focus", (WinReq r) => OpenWindows.Focus(r.Handle) ? Results.Ok() : Results.Conflict(new { error = "Windows did not bring this window to the front" }));
        app.MapPost("/api/u/windows/show", (WinShowReq r) => OpenWindows.Show(r.Handle, r.Show) ? Results.Ok() : Results.BadRequest(new { error = "Window not found" }));
        app.MapPost("/api/u/lock", () => { OpenWindows.Lock(); return Results.Ok(); });

        // Discord (limited by design: voice state and calls are not available to third parties)
        app.MapGet("/api/u/discord", () =>
        {
            var procs = System.Diagnostics.Process.GetProcessesByName("Discord");
            try { return new { running = procs.Length > 0 }; }
            finally { foreach (var p in procs) p.Dispose(); }
        });
        app.MapPost("/api/u/discord/open", (UrlReq r) =>
        {
            var link = Discord.DeepLink(r.Url);
            if (link is null) return Results.BadRequest(new { error = "Paste a channel link (Discord › right-click the channel › Copy link)" });
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true })?.Dispose(); return Results.Ok(); }
            catch (System.ComponentModel.Win32Exception) { return Results.BadRequest(new { error = "Discord is not installed on this PC" }); }
        });

        app.MapGet("/api/u/media", () => media.State);
        app.MapGet("/api/u/media/art", (string id) => media.Art(id) is { } a ? Results.File(a.Bytes, a.ContentType) : Results.NotFound());
        app.MapPost("/api/u/media", async (MediaReq r) => await media.Control(r.Id ?? "", r.Action, r.Position) is { } error ? Results.BadRequest(new { error }) : Results.Ok());
    }
    /// Rejects UNC shares (\\server\share) and Win32 device paths (\\.\, \\?\) to prevent outbound SMB / NTLM leakage.
    internal static bool IsSafeLocalFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(['\r', '\n', '\0']) >= 0) return false;
        var trimmed = path.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal)) return false;
        return Path.IsPathFullyQualified(trimmed) && trimmed.Length >= 3 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && trimmed[2] is '\\' or '/';
    }
}

public static class Discord
{
    /// https://discord.com/channels/{server|@me}/{channel} → discord://-/channels/… (opens the desktop app; joining voice may need a click)
    public static string? DeepLink(string? url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url?.Trim() ?? "", @"^(?:https://(?:www\.|ptb\.|canary\.)?discord(?:app)?\.com/channels/|discord://-/channels/)(\d{5,25}|@me)(?:/(\d{5,25}))?/?$");
        return m.Success ? $"discord://-/channels/{m.Groups[1].Value}" + (m.Groups[2].Success ? "/" + m.Groups[2].Value : "") : null;
    }
}
