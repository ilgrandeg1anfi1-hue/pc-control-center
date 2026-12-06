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
    static long? _checking;

    public static void Map(WebApplication app)
    {
        var runner = app.Services.GetRequiredService<Runner>();
        app.MapGet("/api/tools/updates", () =>
        {
            lock (Gate) return Results.Ok(new { checkedAt = _last?.At, updates = _last?.Items, checking = _checking, rebootPending = RebootPending() });
        });
        app.MapPost("/api/tools/updates/check", () =>
        {
            lock (Gate)
            {
                if (_checking is { } running) return Results.Ok(new { id = running });
                _checking = 0; // reserved until the job has its id
            }
            Runner.Job job;
            try { job = runner.Start("updates", "Ricerca aggiornamenti di Windows", Check); }
            catch { lock (Gate) _checking = null; throw; } // otherwise every later check would answer "id 0" until a restart
            return Results.Ok(new { id = job.Id });

            static Task<int> Check(Runner.Job job, CancellationToken ct)
            {
                lock (Gate) _checking = job.Id;
                try
                {
                    job.Line("Ricerca in corso: può richiedere qualche minuto…");
                    var items = Search();
                    lock (Gate) _last = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), items);
                    job.Line(items.Count == 0 ? "Windows è aggiornato." : $"{items.Count} aggiornamenti disponibili:");
                    foreach (var i in items) job.Line("• " + i.Title);
                    return Task.FromResult(0);
                }
                finally { lock (Gate) _checking = null; }
            }
        });
        app.MapPost("/api/tools/updates/install", () =>
        {
            var job = runner.Start("updates", "Installazione aggiornamenti di Windows", (job, ct) => Task.FromResult(Install(job, ct)));
            return Results.Ok(new { id = job.Id });
        }).RequireConfirm();
    }

    const string Criteria = "IsInstalled=0 and IsHidden=0 and Type='Software'";

    static dynamic Session() => Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)!)!;

    static List<Item> Search()
    {
        var result = Session().CreateUpdateSearcher().Search(Criteria);
        var list = new List<Item>();
        foreach (var u in result.Updates)
            list.Add(new Item((string)u.Identity.UpdateID, (string)u.Title, (long)(decimal)u.MaxDownloadSize, (bool)u.IsDownloaded,
                (int)u.InstallationBehavior.RebootBehavior != 0, u.MsrcSeverity as string));
        return list;
    }

    static int Install(Runner.Job job, CancellationToken ct)
    {
        var session = Session();
        job.Line("Ricerca aggiornamenti…");
        var found = session.CreateUpdateSearcher().Search(Criteria).Updates;
        if ((int)found.Count == 0) { job.Line("Windows è già aggiornato."); return 0; }
        var coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", true)!)!;
        dynamic updates = coll;
        foreach (var u in found)
        {
            if (!(bool)u.EulaAccepted) u.AcceptEula();
            updates.Add(u);
            job.Line("• " + (string)u.Title);
        }
        ct.ThrowIfCancellationRequested();
        job.Line("Download…");
        var dl = session.CreateUpdateDownloader();
        dl.Updates = updates;
        dl.Download();
        ct.ThrowIfCancellationRequested(); // installing cannot be interrupted halfway: stop only before it starts
        job.Line("Installazione…");
        var inst = session.CreateUpdateInstaller();
        inst.Updates = updates;
        var r = inst.Install();
        var code = (int)r.ResultCode; // 2 = succeeded, 3 = succeeded with errors, 4 = failed, 5 = aborted
        for (var i = 0; i < (int)updates.Count; i++)
            job.Line(((int)r.GetUpdateResult(i).ResultCode is 2 ? "✓ " : "✗ ") + (string)updates.Item(i).Title);
        if ((bool)r.RebootRequired) job.Line("Serve un riavvio per completare l'installazione.");
        return code is 2 ? 0 : code;
    }

    /// Windows has installed something that waits for a restart.
    static bool RebootPending()
    {
        try { return (bool)((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.SystemInfo", true)!)!).RebootRequired; }
        catch { return false; }
    }
}
