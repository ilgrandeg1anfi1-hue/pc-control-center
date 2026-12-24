using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Pcc.Agents;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Tests;

[Collection("server")]
public class AgentControlTests
{
    static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    [Fact]
    public void AgentTokens_enforces_scopes_and_revocation()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "t.db"));
            var tokens = new AgentTokens(db);

            var readOnly = tokens.Create("reader", ["read"]);
            var ctrl = tokens.Create("controller", ["control"]);
            var full = tokens.Create("admin-agent", ["danger"]);

            var vRead = tokens.Validate(readOnly.Token);
            Assert.NotNull(vRead);
            Assert.True(vRead!.Allows("read"));
            Assert.False(vRead.Allows("control"));
            Assert.False(vRead.Allows("danger"));

            var vCtrl = tokens.Validate(ctrl.Token);
            Assert.NotNull(vCtrl);
            Assert.True(vCtrl!.Allows("read"));
            Assert.True(vCtrl.Allows("control"));
            Assert.False(vCtrl.Allows("danger"));

            var vFull = tokens.Validate(full.Token);
            Assert.NotNull(vFull);
            Assert.True(vFull!.Allows("danger"));

            // Human-only paths must never be granted to any agent token
            Assert.Null(AgentTokens.RequiredScope("GET", "/api/agent-tokens"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/agent-tokens"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/auth/login"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/settings"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/d/keys"));
            Assert.Null(AgentTokens.RequiredScope("GET", "/api/u/files/raw"));
            Assert.Null(AgentTokens.RequiredScope("GET", "/api/u/context/toasts"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/events/clear"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/remote-access/serve"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/update/install"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/remote/sas"));
            Assert.Null(AgentTokens.RequiredScope("POST", "/api/u/term"));
            Assert.Null(AgentTokens.RequiredScope("GET", "/api/u/jobs")); // holds what terminals, agents and custom actions printed
            Assert.Null(AgentTokens.RequiredScope("GET", "/api/u/jobs/1"));
            Assert.Equal("read", AgentTokens.RequiredScope("GET", "/api/metrics"));
            Assert.Equal("read", AgentTokens.RequiredScope("GET", "/api/diagnostics"));
            Assert.Equal("read", AgentTokens.RequiredScope("GET", "/api/processes"));
            Assert.Equal("read", AgentTokens.RequiredScope("GET", "/api/u/context/volume"));
            Assert.Equal("control", AgentTokens.RequiredScope("POST", "/api/u/apps/launch"));
            Assert.Equal("control", AgentTokens.RequiredScope("POST", "/api/u/windows/close"));
            Assert.Equal("control", AgentTokens.RequiredScope("POST", "/api/u/context/volume"));
            Assert.Equal("danger", AgentTokens.RequiredScope("POST", "/api/power"));

            Assert.True(tokens.Revoke(readOnly.Id));
            Assert.Null(tokens.Validate(readOnly.Token));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task AgentBearer_and_McpServer_work_end_to_end_with_strict_boundaries()
    {
        var dir = Directory.CreateTempSubdirectory();
        var port = FreePort();
        var opts = new Options("run", dir.FullName, port, dir.FullName);
        var app = Server.Build(opts);
        await app.StartAsync();
        try
        {
            var tokens = app.Services.GetRequiredService<AgentTokens>();
            var readTok = tokens.Create("mcp-read", ["read"]);
            var ctrlTok = tokens.Create("mcp-ctrl", ["read", "control"]);
            var baseUri = new Uri($"http://127.0.0.1:{port}");

            using var http = new HttpClient { BaseAddress = baseUri };

            // 1. Read token can read /api/mode and /api/power, but is rejected on POST /api/mode (control) and /api/agent-tokens (human-only)
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/mode"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", readTok.Token);
                using var res = await http.SendAsync(req);
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/mode") { Content = new StringContent("{\"mode\":\"active\"}", Encoding.UTF8, "application/json") })
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", readTok.Token);
                using var res = await http.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
                var body = await res.Content.ReadAsStringAsync();
                Assert.Contains("scope_denied", body);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/agent-tokens"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
                using var res = await http.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            // 2. Spoofed X-Forwarded-For with valid agent token must be rejected
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/mode"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", "100.64.0.2");
                using var res = await http.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            // 3. Control token can call POST /api/mode, but not POST /api/power (danger)
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/mode") { Content = new StringContent("{\"mode\":\"active\"}", Encoding.UTF8, "application/json") })
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
                using var res = await http.SendAsync(req);
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/power") { Content = new StringContent("{\"action\":\"cancel\"}", Encoding.UTF8, "application/json") })
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
                using var res = await http.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            // 4. Full MCP JSON-RPC 2.0 protocol verification
            using var agentClient = new AgentClient(baseUri, ctrlTok.Token);
            var mcp = new McpServer(agentClient);

            var init = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
            Assert.NotNull(init);
            Assert.Equal(McpServer.ProtocolVersion, init!["result"]?["protocolVersion"]?.ToString());

            var notif = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            Assert.Null(notif);

            var list = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            var tools = list?["result"]?["tools"] as JsonArray;
            Assert.NotNull(tools);
            Assert.Equal(15, tools!.Count);

            var statusRes = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"pc_status","arguments":{}}}""");
            Assert.False(statusRes?["result"]?["isError"]?.GetValue<bool>());
            var statusPayload = JsonNode.Parse(statusRes!["result"]!["content"]![0]!["text"]!.ToString())!;
            Assert.True(statusPayload["ok"]!.GetValue<bool>());
            Assert.Equal(Environment.MachineName, statusPayload["observation"]!["machine"]!.ToString());

            // 5. New v1.3 MCP tools: system_diagnostics and processes_list (read scope), plus windows_close scope boundary
            var diagRes = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"system_diagnostics","arguments":{}}}""");
            Assert.False(diagRes?["result"]?["isError"]?.GetValue<bool>());
            var diagText = diagRes!["result"]!["content"]![0]!["text"]!.ToString();
            Assert.DoesNotContain("pcc_ag_", diagText);
            Assert.DoesNotContain(AuthApi.InternalKey, diagText);
            var diagPayload = JsonNode.Parse(diagText)!;
            Assert.True(diagPayload["ok"]!.GetValue<bool>());
            Assert.Equal(Updates.Current, diagPayload["observation"]!["version"]!.ToString());
            Assert.True(diagPayload["observation"]!["process"]!["workingSetBytes"]!.GetValue<long>() > 0);
            Assert.True(diagPayload["observation"]!["database"]!["agentTokens"]!.GetValue<long>() >= 2);

            var procRes = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"processes_list","arguments":{"limit":5}}}""");
            Assert.False(procRes?["result"]?["isError"]?.GetValue<bool>());
            var procPayload = JsonNode.Parse(procRes!["result"]!["content"]![0]!["text"]!.ToString())!;
            Assert.True(procPayload["ok"]!.GetValue<bool>());
            Assert.True(procPayload["observation"]!["count"]!.GetValue<int>() is > 0 and <= 5);

            using var readClient = new AgentClient(baseUri, readTok.Token);
            var readMcp = new McpServer(readClient);
            var closeDenied = await readMcp.HandleLineAsync("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"windows_close","arguments":{"handle":12345}}}""");
            Assert.True(closeDenied?["result"]?["isError"]?.GetValue<bool>());
            Assert.Contains("scope_denied", closeDenied!["result"]!["content"]![0]!["text"]!.ToString());

            // Unauthenticated /api/diagnostics must return 401
            using (var unauthRes = await http.GetAsync("/api/diagnostics"))
                Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

            // Destructive power_action defaults to dryRun=true in MCP so it never shuts down the machine by accident
            var dryPower = await mcp.HandleLineAsync("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"power_action","arguments":{"action":"shutdown","delay":60}}}""");
            Assert.False(dryPower?["result"]?["isError"]?.GetValue<bool>());
            var dryPayload = JsonNode.Parse(dryPower!["result"]!["content"]![0]!["text"]!.ToString())!;
            Assert.True(dryPayload["observation"]!["dryRun"]!.GetValue<bool>());
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { dir.Delete(true); } catch { }
        }
    }
}
