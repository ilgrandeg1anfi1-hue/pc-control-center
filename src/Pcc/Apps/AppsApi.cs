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
            if (!Launcher.Launch(r.Id)) return Results.NotFound(new { error = "App non trovata nel menu Start" });
            return Results.Ok();
        });
        app.MapPost("/api/u/away/close-apps", async () => new { closed = await HeavyApps.Close() }).RequireConfirm(); // unsaved work in them is lost
        app.MapPost("/api/u/apps/uninstall", async (IdReq r) =>
        {
            try
            {
                var error = await Installed.Uninstall(r.Id);
                if (error is not null) return Results.BadRequest(new { error });
                events.Add("warn", "apps", $"Disinstallazione avviata: {Installed.List().FirstOrDefault(a => a.Id == r.Id)?.Name ?? r.Id}");
                return Results.Ok();
            }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            catch (Exception e) { return Results.BadRequest(new { error = "Disinstallazione non avviata: " + e.Message }); }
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
            events.Add(ok ? "info" : "warn", "apps", ok ? $"Aggiornato {r.Id}" : $"Aggiornamento di {r.Id} non riuscito");
            return ok ? Results.Ok(new { log }) : Results.BadRequest(new { error = "Aggiornamento non riuscito", log });
        });

        app.MapGet("/api/u/apps/startup", () => StartupItems.List());

        app.MapGet("/api/u/windows", () => OpenWindows.List());
        app.MapPost("/api/u/windows/close", (WinReq r) => OpenWindows.Close(r.Handle) ? Results.Ok() : Results.NotFound());
        app.MapPost("/api/u/windows/focus", (WinReq r) => { OpenWindows.Focus(r.Handle); return Results.Ok(); });
        app.MapPost("/api/u/windows/show", (WinShowReq r) => OpenWindows.Show(r.Handle, r.Show) ? Results.Ok() : Results.BadRequest(new { error = "Finestra non trovata" }));
        app.MapPost("/api/u/lock", () => { OpenWindows.Lock(); return Results.Ok(); });

        // Discord (limited by design: voice state and calls are not available to third parties)
        app.MapGet("/api/u/discord", () => new { running = System.Diagnostics.Process.GetProcessesByName("Discord").Length > 0 });
        app.MapPost("/api/u/discord/open", (UrlReq r) =>
        {
            var link = Discord.DeepLink(r.Url);
            if (link is null) return Results.BadRequest(new { error = "Incolla il link di un canale (Discord › tasto destro sul canale › Copia link)" });
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
            return Results.Ok();
        });

        app.MapGet("/api/u/media", () => media.State);
        app.MapGet("/api/u/media/art", (string id) => media.Art(id) is { } b ? Results.File(b, "image/jpeg") : Results.NotFound());
        app.MapPost("/api/u/media", async (MediaReq r) => await media.Control(r.Id ?? "", r.Action, r.Position) is { } error ? Results.BadRequest(new { error }) : Results.Ok());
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
