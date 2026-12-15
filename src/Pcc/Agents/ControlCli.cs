using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Agents;

/// Deterministic CLI (`pcc ctl ...` and `pcc token ...`) for scripts, power users, and shell-based AI agents.
public static class ControlCli
{
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public static async Task<int> RunControlAsync(Options o, string[] args)
    {
        var rest = args.Skip(1).ToList();
        string? TakeOpt(string name)
        {
            var i = rest.IndexOf(name);
            if (i < 0) return null;
            var val = i + 1 < rest.Count ? rest[i + 1] : null;
            rest.RemoveAt(i);
            if (val is not null) rest.RemoveAt(i);
            return val;
        }
        bool TakeFlag(string name) => rest.Remove(name);

        var explicitToken = TakeOpt("--token");
        _ = TakeOpt("--port"); // already parsed by Options.Parse
        _ = TakeFlag("--json"); // always outputs structured JSON
        var dryRun = TakeFlag("--dry-run");
        var wait = TakeFlag("--wait");
        var mute = TakeFlag("--mute");
        var unmute = TakeFlag("--unmute");
        var delayStr = TakeOpt("--delay");
        var minsStr = TakeOpt("--minutes");
        var limitStr = TakeOpt("--limit");
        var outPath = TakeOpt("--out");

        if (rest.Count == 0 || rest[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine("""
                usage: pcc ctl <command> [args] [--port N] [--token T]
                  status
                  doctor
                  processes [query] [--limit N]
                  apps list [query] | apps launch <id-or-name>
                  windows list | windows focus <handle-or-title> | windows close <handle-or-title>
                  media status | media <play|pause|toggle|next|prev>
                  volume get | volume set <0-100> [--mute|--unmute]
                  routines list | routines run <id-or-name> [--wait]
                  power <lock|sleep|hibernate|restart|shutdown|cancel> [--delay N] [--dry-run]
                  mode <active|paused> [--minutes N]
                  screenshot [--out path.jpg]
                """);
            return 0;
        }

        var token = AgentClient.ResolveToken(explicitToken);
        using var client = new AgentClient(new Uri($"http://127.0.0.1:{o.Port}"), token);
        var cmd = rest[0].ToLowerInvariant();
        var sub = rest.Count > 1 ? rest[1].ToLowerInvariant() : "";

        JsonObject result;
        switch (cmd)
        {
            case "status":
                result = await client.StatusAsync();
                break;
            case "doctor":
                result = await client.DiagnosticsAsync();
                break;
            case "processes":
                int? procLimit = int.TryParse(limitStr, out var pl) ? pl : null;
                result = await client.ProcessesListAsync(rest.Count > 1 ? string.Join(' ', rest.Skip(1)) : null, procLimit);
                break;
            case "apps" when sub == "list":
                result = await client.AppsListAsync(rest.Count > 2 ? string.Join(' ', rest.Skip(2)) : null);
                break;
            case "apps" when sub == "launch":
                result = await client.AppsLaunchAsync(rest.Count > 2 ? string.Join(' ', rest.Skip(2)) : "");
                break;
            case "windows" when sub == "list":
                result = await client.WindowsListAsync();
                break;
            case "windows" when sub == "focus":
                var arg = rest.Count > 2 ? string.Join(' ', rest.Skip(2)) : "";
                result = long.TryParse(arg, out var h) ? await client.WindowsFocusAsync(h, null) : await client.WindowsFocusAsync(null, arg);
                break;
            case "windows" when sub == "close":
                var closeArg = rest.Count > 2 ? string.Join(' ', rest.Skip(2)) : "";
                result = long.TryParse(closeArg, out var ch) ? await client.WindowsCloseAsync(ch, null) : await client.WindowsCloseAsync(null, closeArg);
                break;
            case "media":
                result = await client.MediaControlAsync(string.IsNullOrEmpty(sub) ? "status" : sub);
                break;
            case "volume" when sub is "" or "get":
                result = await client.VolumeControlAsync(null, null);
                break;
            case "volume" when sub == "set":
                int? lvl = rest.Count > 2 && int.TryParse(rest[2], out var v) ? Math.Clamp(v, 0, 100) : null;
                bool? muted = mute ? true : unmute ? false : null;
                result = await client.VolumeControlAsync(lvl, muted);
                break;
            case "routines" when sub == "list":
                result = await client.RoutinesListAsync();
                break;
            case "routines" when sub == "run":
                result = await client.RoutinesRunAsync(rest.Count > 2 ? string.Join(' ', rest.Skip(2)) : "", wait);
                break;
            case "power":
                int? delay = int.TryParse(delayStr, out var d) ? d : null;
                result = await client.PowerActionAsync(sub, delay, dryRun);
                break;
            case "mode":
                int? mins = int.TryParse(minsStr, out var m) ? m : null;
                result = await client.ModeSetAsync(sub, mins);
                break;
            case "screenshot":
                var (bytes, err) = await client.GetBytesAsync("/api/d/preview");
                if (err is not null || bytes is null)
                {
                    result = new JsonObject { ["ok"] = false, ["action"] = "screenshot", ["error"] = err ?? "Failed" };
                }
                else
                {
                    var dest = outPath ?? Path.Combine(Path.GetTempPath(), $"pcc-screen-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.jpg");
                    await File.WriteAllBytesAsync(dest, bytes);
                    result = new JsonObject { ["ok"] = true, ["action"] = "screenshot", ["verified"] = true, ["path"] = dest, ["bytes"] = bytes.Length };
                }
                break;
            default:
                result = new JsonObject { ["ok"] = false, ["error"] = $"Unknown command: {string.Join(' ', rest)}" };
                break;
        }

        Console.WriteLine(result.ToJsonString(Pretty));
        return result["ok"]?.GetValue<bool>() == true ? 0 : 1;
    }

    public static int RunToken(Options o, string[] args)
    {
        var rest = args.Skip(1).ToList();
        var sub = rest.FirstOrDefault()?.ToLowerInvariant() ?? "help";
        var dbPath = Path.Combine(o.DataDir, "pcc.db");
        if (sub is "help" or "-h" or "--help")
        {
            Console.WriteLine("usage: pcc token <create <name> [--scopes read,control] [--save]|list|revoke <id>> [--data DIR]");
            return 0;
        }
        var db = new Db(dbPath);
        var tokens = new AgentTokens(db);
        switch (sub)
        {
            case "list":
                Console.WriteLine(JsonSerializer.Serialize(tokens.List(), Pretty));
                return 0;
            case "create":
                var name = rest.Count > 1 && !rest[1].StartsWith("--") ? rest[1] : "local-agent";
                var si = rest.IndexOf("--scopes");
                var scopes = si >= 0 && si + 1 < rest.Count ? rest[si + 1].Split(',', StringSplitOptions.RemoveEmptyEntries) : new[] { "read", "control" };
                var created = tokens.Create(name, scopes);
                if (rest.Contains("--save"))
                {
                    var targetDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter");
                    Directory.CreateDirectory(targetDir);
                    var bytes = System.Text.Encoding.UTF8.GetBytes(created.Token);
                    var protectedTok = "dpapi:" + Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
                    File.WriteAllText(Path.Combine(targetDir, "agent-token.txt"), protectedTok);
                }
                Console.WriteLine(JsonSerializer.Serialize(created, Pretty));
                return 0;
            case "revoke":
                if (rest.Count < 2) { Console.Error.WriteLine("Missing token id"); return 2; }
                Console.WriteLine(JsonSerializer.Serialize(new { ok = tokens.Revoke(rest[1]) }, Pretty));
                return 0;
            default:
                Console.Error.WriteLine($"Unknown token subcommand: {sub}");
                return 2;
        }
    }
}
