using System.Runtime.InteropServices;
using Pcc.Auth;

namespace Pcc.Jobs;

/// Windows Update through its COM API (Microsoft.Update.Session), in the service (LocalSystem).
/// Checking and installing are jobs: a search can take minutes. Driver updates are left out on purpose:
/// Windows Update often offers older GPU drivers than the vendor's.
public static class WindowsUpdate
{
    public sealed record Item(string Id, string Title, long Bytes, bool Downloaded, bool Reboot, string? Severity);

    static readonly Lock Gate = new();
    static (long At, List<Item> Items)? _last;
    static long? _checking, _installing;

    public static void Map(WebApplication app)
    {
        var runner = app.Services.GetRequiredService<Runner>();
        app.MapGet("/api/tools/updates", () =>
        {
            lock (Gate) return Results.Ok(new { checkedAt = _last?.At, updates = _last?.Items, checking = _checking is > 0 ? _checking : null, installing = _installing is > 0 ? _installing : null, rebootPending = RebootPending() });
        });
        app.MapPost("/api/tools/updates/check", () =>
        {
            lock (Gate)
            {
                if (_checking is > 0 and var running) return Results.Ok(new { id = running });
                if (_checking == 0) return Results.Conflict(new { error = "Update check is starting" });
                _checking = 0; // reserved until the job has its id
            }
            Runner.Job job;
            try
            {
                job = runner.Start("updates", "Checking for Windows updates", Check);
                lock (Gate) { if (_checking == 0) _checking = job.Id; }
            }
            catch { lock (Gate) _checking = null; throw; }
            return Results.Ok(new { id = job.Id });

            static Task<int> Check(Runner.Job job, CancellationToken ct)
            {
                lock (Gate) _checking = job.Id;
                try
                {
                    job.Line("Searching: this can take a few minutes…");
                    var items = Search(ct);
                    lock (Gate) _last = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), items);
                    job.Line(items.Count == 0 ? "Windows is up to date." : $"{items.Count} updates available:");
                    foreach (var i in items) job.Line("• " + i.Title);
                    return Task.FromResult(0);
                }
                finally { lock (Gate) _checking = null; }
            }
        });
        app.MapPost("/api/tools/updates/install", () =>
        {
            lock (Gate)
            {
                if (_installing is > 0 and var running) return Results.Ok(new { id = running });
                if (_installing == 0) return Results.Conflict(new { error = "Update installation is starting" });
                _installing = 0;
            }
            Runner.Job job;
            try
            {
                job = runner.Start("updates", "Installing Windows updates", (j, ct) =>
                {
                    lock (Gate) _installing = j.Id;
                    try { return Task.FromResult(Install(j, ct)); }
                    finally { lock (Gate) { _installing = null; _last = null; } }
                });
                lock (Gate) { if (_installing == 0) _installing = job.Id; }
            }
            catch { lock (Gate) _installing = null; throw; }
            return Results.Ok(new { id = job.Id });
        }).RequireConfirm();
    }

    const string Criteria = "IsInstalled=0 and IsHidden=0 and Type='Software'";

    static dynamic Session() => Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)!)!;

    static void ReleaseCom(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
            try { Marshal.ReleaseComObject(com); } catch { }
    }

    static List<Item> Search(CancellationToken ct)
    {
        object? session = null, searcher = null, result = null, updates = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            session = Session();
            searcher = ((dynamic)session).CreateUpdateSearcher();
            result = ((dynamic)searcher).Search(Criteria);
            ct.ThrowIfCancellationRequested();
            updates = ((dynamic)result).Updates;
            var list = new List<Item>();
            foreach (var u in (dynamic)updates)
            {
                object? identity = null, behavior = null;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    identity = u.Identity;
                    behavior = u.InstallationBehavior;
                    list.Add(new Item((string)((dynamic)identity).UpdateID, (string)u.Title, (long)(decimal)u.MaxDownloadSize, (bool)u.IsDownloaded,
                        (int)((dynamic)behavior).RebootBehavior != 0, u.MsrcSeverity as string));
                }
                finally { ReleaseCom(behavior); ReleaseCom(identity); ReleaseCom(u); }
            }
            return list;
        }
        finally { ReleaseCom(updates); ReleaseCom(result); ReleaseCom(searcher); ReleaseCom(session); }
    }

    static int Install(Runner.Job job, CancellationToken ct)
    {
        object? session = null, searcher = null, result = null, found = null, coll = null, dl = null, dlRes = null, ready = null, inst = null, r = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            session = Session();
            job.Line("Searching for updates…");
            searcher = ((dynamic)session).CreateUpdateSearcher();
            result = ((dynamic)searcher).Search(Criteria);
            found = ((dynamic)result).Updates;
            if ((int)((dynamic)found).Count == 0) { job.Line("Windows is already up to date."); return 0; }
            coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", true)!)!;
            dynamic updates = coll;
            foreach (var u in (dynamic)found)
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (!(bool)u.EulaAccepted) u.AcceptEula();
                    updates.Add(u);
                    job.Line("• " + (string)u.Title);
                }
                finally { ReleaseCom(u); }
            }
            ct.ThrowIfCancellationRequested();
            job.Line("Downloading…");
            dl = ((dynamic)session).CreateUpdateDownloader();
            ((dynamic)dl).Updates = updates;
            dlRes = ((dynamic)dl).Download();
            var dlCode = (int)((dynamic)dlRes).ResultCode;
            ct.ThrowIfCancellationRequested();
            ready = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", true)!)!;
            dynamic toInstall = ready;
            for (var i = 0; i < (int)updates.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                object? u = null;
                try
                {
                    u = updates.Item(i);
                    if ((bool)((dynamic)u).IsDownloaded) toInstall.Add(u);
                    else job.Line("✗ Download failed: " + (string)((dynamic)u).Title);
                }
                finally { ReleaseCom(u); }
            }
            if ((int)toInstall.Count == 0) { job.Line($"No updates were downloaded (result code {dlCode})."); return dlCode == 2 ? 0 : Math.Max(1, dlCode); }
            ct.ThrowIfCancellationRequested(); // installing cannot be interrupted halfway: stop only before it starts
            job.Line("Installing…");
            inst = ((dynamic)session).CreateUpdateInstaller();
            ((dynamic)inst).Updates = toInstall;
            r = ((dynamic)inst).Install();
            var code = (int)((dynamic)r).ResultCode; // 2 = succeeded, 3 = succeeded with errors, 4 = failed, 5 = aborted
            for (var i = 0; i < (int)toInstall.Count; i++)
            {
                object? ur = null, ui = null;
                try
                {
                    ur = ((dynamic)r).GetUpdateResult(i);
                    ui = toInstall.Item(i);
                    job.Line(((int)((dynamic)ur).ResultCode is 2 ? "✓ " : "✗ ") + (string)((dynamic)ui).Title);
                }
                finally { ReleaseCom(ur); ReleaseCom(ui); }
            }
            if ((bool)((dynamic)r).RebootRequired) job.Line("A restart is needed to finish the installation.");
            return code is 2 ? 0 : code;
        }
        finally
        {
            ReleaseCom(r); ReleaseCom(inst); ReleaseCom(ready); ReleaseCom(dlRes); ReleaseCom(dl);
            ReleaseCom(coll); ReleaseCom(found); ReleaseCom(result); ReleaseCom(searcher); ReleaseCom(session);
        }
    }

    /// Windows has installed something that waits for a restart.
    static bool RebootPending()
    {
        object? info = null;
        try
        {
            info = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.SystemInfo", true)!)!;
            return (bool)((dynamic)info).RebootRequired;
        }
        catch { return false; }
        finally { if (info is not null && System.Runtime.InteropServices.Marshal.IsComObject(info)) try { System.Runtime.InteropServices.Marshal.ReleaseComObject(info); } catch { } }
    }
}
