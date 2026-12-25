using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Agents;

/// Model Context Protocol (MCP) JSON-RPC 2.0 server over stdio (`pcc mcp`).
/// Zero external SDK dependencies: line-delimited JSON on stdin/stdout; diagnostics strictly on stderr.
public sealed class McpServer(AgentClient client)
{
    public const string ProtocolVersion = "2024-11-05";

    public static async Task<int> RunStdioAsync(Options o, string[] args)
    {
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var token = AgentClient.ResolveToken(Arg("--token"));
        using var client = new AgentClient(new Uri($"http://127.0.0.1:{o.Port}"), token);
        var server = new McpServer(client);
        using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        await server.ServeAsync(reader, writer, CancellationToken.None);
        return 0;
    }

    public async Task ServeAsync(TextReader input, TextWriter output, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await input.ReadLineAsync(ct);
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var response = await HandleLineAsync(line, ct);
            if (response is not null)
                await output.WriteLineAsync(response.ToJsonString());
        }
    }

    public async Task<JsonObject?> HandleLineAsync(string rawLine, CancellationToken ct = default)
    {
        JsonNode? doc;
        try { doc = JsonNode.Parse(rawLine); }
        catch (JsonException)
        {
            return ErrorResponse(null, -32700, "Parse error");
        }
        if (doc is not JsonObject req) return ErrorResponse(null, -32600, "Invalid Request");

        var id = req["id"]?.DeepClone();
        var method = req["method"]?.ToString();
        var paramsObj = req["params"] as JsonObject;
        if (string.IsNullOrEmpty(method)) return ErrorResponse(id, -32600, "Missing method");

        // Notifications have no id and must not receive a response.
        if (method.StartsWith("notifications/", StringComparison.Ordinal)) return null;

        return method switch
        {
            "initialize" => ResultResponse(id, new JsonObject
            {
                ["protocolVersion"] = ProtocolVersion,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                ["serverInfo"] = new JsonObject { ["name"] = "pc-control-center", ["version"] = Core.Updates.Current },
            }),
            "ping" => ResultResponse(id, new JsonObject()),
            "tools/list" => ResultResponse(id, new JsonObject { ["tools"] = ToolDefinitions() }),
            "tools/call" => await HandleToolCallAsync(id, paramsObj, ct),
            _ => id is null ? null : ErrorResponse(id, -32601, $"Method not found: {method}"),
        };
    }

    async Task<JsonObject> HandleToolCallAsync(JsonNode? id, JsonObject? p, CancellationToken ct)
    {
        var name = p?["name"]?.ToString() ?? "";
        var args = p?["arguments"] as JsonObject ?? new JsonObject();

        if (name == "pc_screenshot")
        {
            var (bytes, err) = await client.GetBytesAsync("/api/d/preview", ct);
            if (err is not null || bytes is null)
                return ToolResult(id, new JsonObject { ["ok"] = false, ["action"] = "pc_screenshot", ["error"] = err ?? "Preview unavailable" }, isError: true);
            return ResultResponse(id, new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(bytes), ["mimeType"] = "image/jpeg" },
                    new JsonObject { ["type"] = "text", ["text"] = JsonSerializer.Serialize(new { ok = true, action = "pc_screenshot", bytes = bytes.Length }) },
                },
                ["isError"] = false,
            });
        }

        JsonObject res = name switch
        {
            "pc_status" => await client.StatusAsync(ct),
            "system_diagnostics" => await client.DiagnosticsAsync(ct),
            "processes_list" => await client.ProcessesListAsync(Str(args, "query"), Int(args, "limit"), ct),
            "apps_list" => await client.AppsListAsync(Str(args, "query"), ct),
            "apps_launch" => await client.AppsLaunchAsync(Str(args, "app") ?? "", ct),
            "windows_list" => await client.WindowsListAsync(ct),
            "windows_focus" => await client.WindowsFocusAsync(Long(args, "handle"), Str(args, "title"), ct),
            "windows_close" => await client.WindowsCloseAsync(Long(args, "handle"), Str(args, "title"), ct),
            "media_control" => await client.MediaControlAsync(Str(args, "action") ?? "status", Str(args, "id"), ct),
            "volume_control" => await client.VolumeControlAsync(Int(args, "level"), Bool(args, "muted"), ct),
            "routines_list" => await client.RoutinesListAsync(ct),
            "routines_run" => await client.RoutinesRunAsync(Str(args, "routine") ?? "", Bool(args, "wait") ?? false, ct),
            "power_action" => await client.PowerActionAsync(
                Str(args, "action") ?? "",
                Int(args, "delay"),
                // Safety default: destructive shutdown/restart require explicit dryRun=false
                Bool(args, "dryRun") ?? (Str(args, "action")?.Trim().ToLowerInvariant() is "shutdown" or "restart"),
                ct),
            "mode_set" => await client.ModeSetAsync(Str(args, "mode") ?? "active", Int(args, "minutes"), ct),
            _ => new JsonObject { ["ok"] = false, ["error"] = $"Unknown tool: {name}" },
        };

        var isErr = res["ok"]?.GetValue<bool>() != true;
        return ToolResult(id, res, isErr);
    }

    public static JsonArray ToolDefinitions() =>
    [
        Tool("pc_status", "Read live PC telemetry (CPU, GPU, RAM, temps, uptime), pause mode, active foreground app, and power capabilities.", Schema()),
        Tool("pc_screenshot", "Capture a live JPEG screenshot of the PC desktop so the agent can visually verify UI state.", Schema()),
        Tool("system_diagnostics", "Read PC Control Center service health diagnostics (version, uptime, memory/handles, helper processes, database size, active streams, sensor source).", Schema()),
        Tool("processes_list", "List running Windows processes sorted by CPU and memory usage, optionally filtered by process name.", Schema(("query", "string", "Optional case-insensitive process name filter"), ("limit", "integer", "Max processes to return (1–100, default 20)"))),
        Tool("apps_list", "List launchable Start menu applications on the PC, optionally filtered by a search query.", Schema(("query", "string", "Optional case-insensitive filter by app name or ID"))),
        Tool("apps_launch", "Launch a Start menu application by exact ID or name substring, and verify whether its window appeared.", Schema(("app", "string", "Application name or Start menu ID")), ["app"]),
        Tool("windows_list", "List currently open desktop windows with their numeric handle, title, and process name.", Schema()),
        Tool("windows_focus", "Bring an open desktop window to the foreground by numeric handle or title substring.", Schema(("handle", "integer", "Window handle from windows_list"), ("title", "string", "Case-insensitive window title or process substring"))),
        Tool("windows_close", "Gracefully close an open desktop window (WM_CLOSE) by numeric handle or title substring and verify closure.", Schema(("handle", "integer", "Window handle from windows_list"), ("title", "string", "Case-insensitive window title or process substring"))),
        Tool("media_control", "Inspect or control active Windows media playback (play, pause, toggle, next, prev, status).", Schema(("action", "string", "One of: status, play, pause, toggle, next, prev"), ("id", "string", "Optional player session ID")), ["action"]),
        Tool("volume_control", "Get or set Windows master audio volume (0–100) and mute state. Omit both arguments to only read current volume.", Schema(("level", "integer", "Master volume 0–100"), ("muted", "boolean", "True to mute, false to unmute"))),
        Tool("routines_list", "List saved PC Control Center routines with their numeric ID, name, trigger schedule, and steps.", Schema()),
        Tool("routines_run", "Execute a saved routine by ID or name. Set wait=true to poll until the job completes.", Schema(("routine", "string", "Routine numeric ID or name"), ("wait", "boolean", "Wait up to 30 s for completion")), ["routine"]),
        Tool("power_action", "Control PC power state (lock, sleep, hibernate, restart, shutdown, cancel). Destructive shutdown/restart default to dryRun=true unless dryRun=false is explicitly passed.", Schema(("action", "string", "One of: lock, sleep, hibernate, restart, shutdown, cancel"), ("delay", "integer", "Optional delay in seconds for shutdown/restart"), ("dryRun", "boolean", "Preview without executing (default true for shutdown/restart)")), ["action"]),
        Tool("mode_set", "Switch PC Control Center between active and paused (resource-saving) mode.", Schema(("mode", "string", "Either 'active' or 'paused'"), ("minutes", "integer", "Optional pause duration in minutes")), ["mode"]),
    ];

    static JsonObject Tool(string name, string desc, JsonObject inputSchema, string[]? required = null)
    {
        if (required is { Length: > 0 })
        {
            var req = new JsonArray();
            foreach (var r in required) req.Add(r);
            inputSchema["required"] = req;
        }
        return new JsonObject { ["name"] = name, ["description"] = desc, ["inputSchema"] = inputSchema };
    }

    static JsonObject Schema(params (string Name, string Type, string Desc)[] props)
    {
        var p = new JsonObject();
        foreach (var (n, t, d) in props)
            p[n] = new JsonObject { ["type"] = t, ["description"] = d };
        return new JsonObject { ["type"] = "object", ["properties"] = p, ["additionalProperties"] = false };
    }

    static JsonObject ToolResult(JsonNode? id, JsonObject payload, bool isError) => ResultResponse(id, new JsonObject
    {
        ["content"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = payload.ToJsonString() } },
        ["isError"] = isError,
    });

    static JsonObject ResultResponse(JsonNode? id, JsonObject result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result,
    };

    static JsonObject ErrorResponse(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    static string? Str(JsonObject o, string k) => o[k]?.ToString();
    static int? Int(JsonObject o, string k) => o[k] is { } n && int.TryParse(n.ToString(), out var v) ? v : null;
    static long? Long(JsonObject o, string k) => o[k] is { } n && long.TryParse(n.ToString(), out var v) ? v : null;
    static bool? Bool(JsonObject o, string k) => o[k] is { } n && bool.TryParse(n.ToString(), out var v) ? v : null;
}
