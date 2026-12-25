using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Agents;

/// AI command center, user helper: any agent CLI or app, structured Claude Code sessions, projects with permission profiles, web terminals.
public static class AgentsApi
{
    public record StartReq(long? ProjectId, string? Cwd, string Prompt, string? Resume, string? Model);
    public record TextReq(string Text);
    public record AnswerReq(string RequestId, bool Allow, string? Message);
    public record ProjectReq(string Name, string Dir, string Profile);
    public record TermReq(string Shell, string? Cwd, int Cols, int Rows);
    public record CustomReq(string? Name, string? Command);

    // windowed AI apps, matched by Start menu name
    static readonly string[] AgentApps = ["Claude", "ChatGPT", "Codex", "Copilot", "Cursor", "Windsurf", "Antigravity", "Gemini", "Perplexity", "LM Studio", "Ollama", "Kiro", "Zed", "Trae"];

    public static void MapUser(WebApplication app)
    {
        var claude = app.Services.GetRequiredService<Claude>();
        var terms = app.Services.GetRequiredService<Terminals>();
        var o = app.Services.GetRequiredService<Options>();
        var db = app.Services.GetRequiredService<Db>();

        List<(long Id, string Name, string Dir, string Profile)> Projects() =>
            db.Query("select id,name,dir,profile from agent_projects order by name", r => (r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)));

        app.MapGet("/api/u/agents", () => new
        {
            claude = Claude.Exe() is not null,
            sessions = claude.List(),
            history = claude.Recent(),
            projects = Projects().Select(p => new { id = p.Id, name = p.Name, dir = p.Dir, profile = p.Profile }),
        });

        app.MapPost("/api/u/agents", (StartReq r) => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(r.Prompt)) return Results.BadRequest(new { error = "Enter a prompt" });
            // both become CLI arguments: a value starting with "-" could be read as a flag (e.g. one that skips permissions)
            if (!ValidArg(r.Model) || !ValidArg(r.Resume)) return Results.BadRequest(new { error = "Invalid model or session" });
            var project = r.ProjectId is { } pid ? Projects().FirstOrDefault(p => p.Id == pid) : default;
            if (r.ProjectId is not null && project.Dir is null) return Results.NotFound(new { error = "Project not found" });
            if (r.Cwd is not null && !Apps.AppsApi.IsSafeLocalFolderPath(r.Cwd)) return Results.BadRequest(new { error = "Enter a valid local folder path" });
            // without a project every tool asks first
            var (cwd, profile) = project.Dir is not null ? (project.Dir, project.Profile) : (r.Cwd ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ask");
            var s = claude.Start(cwd, profile, r.Prompt.Trim(), r.Resume, r.Model);
            return Results.Ok(new { id = s.Id });
        })).RequireConfirm(); // an agent runs tools on the PC: starting, messaging and approving need the password, like a terminal

        // once ended it is a transcript like those in the activity list: the password (SECURITY.md)
        app.MapGet("/api/u/agents/{id}", (string id, HttpContext ctx) => claude.Get(id) is not { } s ? Results.NotFound()
            : !Readable(s, Pcc.Auth.AuthApi.Caller(ctx).Confirmed) ? Results.Json(new { error = "confirm" }, statusCode: 403)
            : Results.Ok(new { summary = s.Summary(), events = claude.Events(s) }));
        app.MapPost("/api/u/agents/{id}/message", (string id, TextReq r) =>
        {
            if (claude.Get(id) is not { } s || s.Status == "exited") return Results.NotFound(new { error = "Session ended" });
            if (string.IsNullOrWhiteSpace(r.Text)) return Results.BadRequest(new { error = "Empty message" });
            try { claude.Send(s, r.Text.Trim()); return Results.Ok(); }
            catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
        }).RequireConfirm();
        app.MapPost("/api/u/agents/{id}/permission", (string id, AnswerReq r) =>
            claude.Get(id) is { } s && claude.Answer(s, r.RequestId, r.Allow, r.Message) ? Results.Ok() : Results.NotFound(new { error = "Request already handled" })).RequireConfirm();
        app.MapPost("/api/u/agents/{id}/stop", (string id) => { if (claude.Get(id) is { } s) claude.Stop(s); return Results.Ok(); });
        app.MapDelete("/api/u/agents/{id}", (string id) => { claude.Close(id); return Results.Ok(); });

        // projects decide where an agent works and which tools it may use without asking: adding one needs the password
        app.MapPost("/api/u/agents/projects", (ProjectReq r) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name) || !Apps.AppsApi.IsSafeLocalFolderPath(r.Dir) || !Directory.Exists(r.Dir)) return Results.BadRequest(new { error = "Invalid name or folder" });
            if (r.Profile is not ("ask" or "read" or "edit" or "full")) return Results.BadRequest(new { error = "Invalid profile" });
            db.Exec("insert into agent_projects(name,dir,profile) values($n,$d,$p)", ("$n", r.Name.Trim()), ("$d", Path.GetFullPath(r.Dir)), ("$p", r.Profile));
            return Results.Ok();
        }).RequireConfirm();
        app.MapDelete("/api/u/agents/projects/{id:long}", (long id) => { db.Exec("delete from agent_projects where id=$id", ("$id", id)); return Results.Ok(); }).RequireConfirm();

        // any agent: CLIs open in a web terminal, windowed apps start on the PC and are used from the remote desktop
        app.MapGet("/api/u/agents/launchers", () => new
        {
            clis = Terminals.Shells(Terminals.Custom(db)).Where(s => s.Agent).Select(s => new { s.Id, s.Name, custom = s.Id.StartsWith("custom-") }),
            apps = Apps.Launcher.List().Where(a => AgentApps.Any(n => a.Name.Contains(n, StringComparison.OrdinalIgnoreCase))).Select(a => new { a.Id, a.Name }),
        });
        app.MapPost("/api/u/agents/custom", (CustomReq r) =>
        {
            if (Terminals.CustomError(r.Name, r.Command) is { } error) return Results.BadRequest(new { error });
            var list = Terminals.Custom(db);
            list.Add(new(Guid.NewGuid().ToString("N")[..8], r.Name!.Trim(), r.Command!.Trim()));
            Terminals.SaveCustom(db, list);
            return Results.Ok();
        }).RequireConfirm(); // the command runs on the PC, like a terminal
        app.MapDelete("/api/u/agents/custom/{id}", (string id) =>
        {
            Terminals.SaveCustom(db, Terminals.Custom(db).Where(c => "custom-" + c.Id != id && c.Id != id).ToList());
            return Results.Ok();
        }).RequireConfirm();

        app.MapGet("/api/u/term", (HttpContext ctx) => new { shells = Terminals.Shells(Terminals.Custom(db)).Select(s => new { s.Id, s.Name, s.Agent }), sessions = terms.List(Pcc.Auth.AuthApi.Caller(ctx).Session) });
        app.MapPost("/api/u/term", (TermReq r, HttpContext ctx) => Guard(() => !string.IsNullOrWhiteSpace(r.Cwd) && !Apps.AppsApi.IsSafeLocalFolderPath(r.Cwd)
            ? Results.BadRequest(new { error = "Enter a valid local folder path" })
            : Results.Ok(new { id = terms.Open(r.Shell, r.Cwd, r.Cols, r.Rows, Pcc.Auth.AuthApi.Caller(ctx).Session).Id }))).RequireConfirm(); // a shell runs anything, like custom actions
        // another session's terminal (another device, or a sign-in after the one that opened it): the password again, then it is ours
        app.MapPost("/api/u/term/{id:int}/claim", (int id, HttpContext ctx) =>
        {
            if (terms.Get(id) is not { } pty) return Results.NotFound(new { error = "Terminal not found" });
            pty.Owner = Pcc.Auth.AuthApi.Caller(ctx).Session;
            return Results.Ok();
        }).RequireConfirm();
        app.MapDelete("/api/u/term/{id:int}", (int id, HttpContext ctx) =>
        {
            var (me, confirmed) = Pcc.Auth.AuthApi.Caller(ctx);
            if (terms.Get(id) is { } pty && !Terminals.CanAttach(pty, me) && !confirmed) return Results.Json(new { error = "confirm" }, statusCode: 403);
            terms.Close(id);
            return Results.Ok();
        });
        // the service, when a session signs out (also reachable by a browser, which can then only close its own terminals)
        app.MapPost("/api/u/term/ended", (HttpContext ctx) => Pcc.Auth.AuthApi.Caller(ctx).Session is { } me ? Results.Ok(new { closed = terms.CloseOwnedBy([me]) }) : Results.Ok(new { closed = 0 }));
        if (!o.IsHelper) Pcc.Auth.AuthApi.SessionsEnded += ids => terms.CloseOwnedBy(ids); // portable and dev: no service in between
        app.Map("/ws/u/term/{id:int}", async (int id, HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest || terms.Get(id) is not { } pty) { ctx.Response.StatusCode = 404; return; }
            // attaching gives the shell: only the owner session (re-attaching after a dropped connection), never a session that just signed in
            if (!Terminals.CanAttach(pty, Pcc.Auth.AuthApi.Caller(ctx).Session)) { ctx.Response.StatusCode = 403; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await Terminals.Attach(pty, ws, ctx.RequestAborted);
        });
    }

    internal static bool Readable(Claude.Session s, bool confirmed) => confirmed || s.Status != "exited";

    internal static bool ValidArg(string? v) => string.IsNullOrEmpty(v) || System.Text.RegularExpressions.Regex.IsMatch(v, @"^[A-Za-z0-9][A-Za-z0-9._:\[\]-]{0,99}$");

    static IResult Guard(Func<IResult> f)
    {
        try { return f(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (System.ComponentModel.Win32Exception e) { return Results.BadRequest(new { error = "Failed to start: " + e.Message }); }
    }
}
