using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Power;

/// Wake-on-LAN setup: what this PC needs (checked), what only the user can do (BIOS, router, VPN: confirmed by hand),
/// fixes for a few Windows settings (with consent, previous value kept for undo) and a real test (sleep or shut down,
/// then the router wakes it). The PC cannot wake itself: only the result after the fact is evaluated here.
public static class Wake
{
    public record ManualReq(string Id, bool Done);
    public record FixReq(string Id, bool Undo = false);
    public record TestReq(string Kind);
    public record SendReq(string Mac, string? Broadcast = null, int Port = 9);
    public record Check(string Id, string Label, string State, string Detail, string? Fix = null, bool Undo = false, string[]? Parts = null);
    public record Nic(string Name, string Description, string Mac, string? Ip, string? Gateway = null, string? Broadcast = null);
    public record Adapter(string adapter, string name, string value, string keyword, string raw);
    public record Test(long Started, string Result = "pending", string? Source = null, bool Confirmed = false);

    /// What the PC reports; slow (PowerShell, powercfg), so cached for 60 s.
    sealed record Probe(List<Nic> Nics, int FastStartup, List<Adapter> Adapters, string[]? Armed, string? Board);

    static readonly string[] ManualIds = ["bios", "router", "vpn"];
    static readonly string[] Fixable = ["magic", "s5", "armed", "faststartup", "speed", "pme"];
    static readonly string[] S5Keywords = ["WakeOnMagicPacketFromS5", "S5WakeOnLan", "ShutdownWakeOnLan"];
    static readonly SemaphoreSlim CacheGate = new(1, 1);
    static (DateTime At, Probe P)? _cache;

    public static void Map(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/power/wake", async (CancellationToken ct) => State(db, await GetAsync(ct: ct)));

        app.MapPost("/api/power/wake/manual", async (ManualReq r, CancellationToken ct) =>
        {
            if (!ManualIds.Contains(r.Id)) return Results.BadRequest(new { error = "Invalid step" });
            var done = Manual(db);
            if (r.Done) done.Add(r.Id); else done.Remove(r.Id);
            db.Set("wake_manual", JsonSerializer.Serialize(done));
            return Results.Ok(State(db, await GetAsync(ct: ct)));
        });

        app.MapPost("/api/power/wake/fix", async (FixReq r, CancellationToken ct) =>
        {
            if (!Fixable.Contains(r.Id)) return Results.BadRequest(new { error = "This setting can't be changed from here" });
            var p = await GetAsync(force: true, ct);
            var nic = p.Nics.FirstOrDefault();
            if (r.Id != "faststartup" && nic is null) return Results.BadRequest(new { error = "No active wired network adapter" });
            var before = Current(p, r.Id, nic);
            var key = "wake_prev_" + r.Id;
            string target;
            if (r.Undo)
            {
                if (db.Get(key) is not { } prev) return Results.BadRequest(new { error = "Nothing to undo" });
                target = prev;
            }
            else
            {
                target = r.Id is "faststartup" or "speed" ? "0" : "1";
                if (before == target) return Results.Ok(State(db, p)); // already right: nothing to run
                if (before is null) return Results.BadRequest(new { error = "Setting not available on this network adapter" });
            }
            var s5Key = r.Id == "s5" && nic is not null ? S5Keyword(p, nic) : null;
            var (exe, args) = FixCommand(r.Id, nic?.Name ?? "", nic?.Description ?? "", target, s5Key);
            // the original value, kept across repeated fixes. Saved first: the page may be closed, or the adapter slow to return, after the setting has changed
            var saved = !r.Undo && db.Get(key) is null;
            if (saved) db.Set(key, before);
            var (code, output) = await RunArgsAsync(exe, args, ct);
            if (code != 0)
            {
                if (saved) db.Set(key, null);
                return Results.Json(new { error = $"The command failed ({code}): {output.Trim()}" }, statusCode: 502);
            }
            // Set-NetAdapterAdvancedProperty resets the NIC link for 2-5 s: retry briefly until the adapter comes back up
            p = await GetAsync(force: true, ct);
            var after = Current(p, r.Id, p.Nics.FirstOrDefault(n => nic is not null && n.Name == nic.Name) ?? nic);
            if (r.Id is "magic" or "s5" or "speed" or "pme")
                for (var i = 0; i < 10 && (p.Nics.Count == 0 || after != target); i++)
                {
                    await Task.Delay(500, ct);
                    p = await GetAsync(force: true, ct);
                    after = Current(p, r.Id, p.Nics.FirstOrDefault(n => nic is not null && n.Name == nic.Name) ?? nic);
                }
            if (after != target) return Results.Json(new { error = "The command ran but the setting did not change" }, statusCode: 502);
            if (r.Undo) db.Set(key, null);
            events.Add("warn", "power", r.Undo ? (EventText)$"Wake on LAN: {Label(r.Id)} restored (was {before ?? "–"}, now {after})" : $"Wake on LAN: {Label(r.Id)} changed (was {before ?? "–"}, now {after})");
            return Results.Ok(State(db, p));
        }).RequireConfirm();

        app.MapPost("/api/power/wake/test", (TestReq r) =>
        {
            if (r.Kind is not ("sleep" or "shutdown")) return Results.BadRequest(new { error = "Invalid test" });
            if (r.Kind == "sleep" && !PowerApi.CanSleep()) return Results.BadRequest(new { error = "This PC does not support sleep" });
            db.Set("wake_test_" + r.Kind, JsonSerializer.Serialize(new Test(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), Hub.Json));
            events.Add("warn", "power", r.Kind == "sleep" ? "Wake on LAN test: sleep in 3 seconds" : "Wake on LAN test: shutdown in 5 seconds");
            if (r.Kind == "sleep") PowerApi.Suspend(false, m => { db.Set("wake_test_sleep", null); events.Add("warn", "power", $"Wake on LAN test cancelled: {m}"); }, 3000);
            else if (PowerApi.Shutdown("/s", 5) is { } error) { db.Set("wake_test_shutdown", null); return Results.Json(new { error }, statusCode: 500); }
            return Results.Ok();
        }).RequireConfirm();

        // the user says the PC really came back from the router (Windows often cannot tell the wake source)
        app.MapPost("/api/power/wake/confirm", async (TestReq r, CancellationToken ct) =>
        {
            if (r.Kind is not ("sleep" or "shutdown") || Tests(db).GetValueOrDefault(r.Kind) is not { } t || t.Result == "pending") return Results.BadRequest(new { error = "No completed test to confirm" });
            db.Set("wake_test_" + r.Kind, JsonSerializer.Serialize(t with { Confirmed = true }, Hub.Json));
            events.Add("info", "power", "Wake on LAN confirmed working");
            return Results.Ok(State(db, await GetAsync(ct: ct)));
        });

        // Sends a standard 102-byte WoL Magic Packet over the local LAN (strictly private/broadcast IPv4 only, never public internet).
        // Explicitly distinguishes packet transmission from confirming that the target PC actually woke up.
        app.MapPost("/api/power/wake/send", async (SendReq r, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Mac)) return Results.BadRequest(new { error = "MAC address required" });
            var port = r.Port <= 0 ? 9 : r.Port;
            if (port is < 1 or > 65535) return Results.BadRequest(new { error = "Invalid UDP port" });
            var nic = (await GetAsync(ct: ct)).Nics.FirstOrDefault();
            var target = string.IsNullOrWhiteSpace(r.Broadcast) ? nic?.Broadcast ?? "255.255.255.255" : r.Broadcast.Trim();
            if (!IPAddress.TryParse(target, out var ip) || !IsPrivateOrBroadcastIpv4(ip))
                return Results.BadRequest(new { error = "Only private LAN IPv4 or broadcast addresses are allowed" });
            byte[] packet;
            string normalizedMac;
            try { (packet, normalizedMac) = BuildMagicPacket(r.Mac); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            var bindIp = nic?.Ip is { } s && IPAddress.TryParse(s, out var parsedBind) && parsedBind.AddressFamily == AddressFamily.InterNetwork ? parsedBind : null;
            var targets = SendMagicPacket(packet, ip, port, bindIp);
            events.Add("info", "power", $"Wake on LAN magic packet sent for {normalizedMac} to {string.Join(", ", targets)}:{port}");
            return Results.Ok(new
            {
                packetSent = true,
                awakeVerified = false,
                mac = normalizedMac,
                targets,
                port,
                note = "Magic packet transmitted on the local network; delivery does not verify that the target device powered on.",
            });
        }).RequireConfirm();
    }

    static async Task<Probe> GetAsync(bool force = false, CancellationToken ct = default)
    {
        await CacheGate.WaitAsync(ct);
        try
        {
            if (!force && _cache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromSeconds(60)) return c.P;
            var p = await ReadAsync(ct);
            _cache = (DateTime.UtcNow, p);
            return p;
        }
        finally { CacheGate.Release(); }
    }

    static readonly string[] ExcludedNicTerms = ["Virtual", "Filter-", "Hyper-V", "vEthernet", "VMware", "TAP-Windows", "Wintun", "WireGuard", "Tailscale", "Bluetooth", "Loopback"];

    internal static bool IsPhysicalWiredNic(NetworkInterface n) =>
        n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
        && n.OperationalStatus == OperationalStatus.Up
        && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
        && !ExcludedNicTerms.Any(t => n.Description.Contains(t, StringComparison.OrdinalIgnoreCase) || n.Name.Contains(t, StringComparison.OrdinalIgnoreCase));

    internal static string? ComputeBroadcast(IPAddress? ip, IPAddress? mask)
    {
        if (ip is null || mask is null || ip.AddressFamily != AddressFamily.InterNetwork || mask.AddressFamily != AddressFamily.InterNetwork) return null;
        var a = ip.GetAddressBytes();
        var m = mask.GetAddressBytes();
        var b = new byte[4];
        for (var i = 0; i < 4; i++) b[i] = (byte)(a[i] | ~m[i]);
        return new IPAddress(b).ToString();
    }

    static async Task<Probe> ReadAsync(CancellationToken ct)
    {
        var nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(IsPhysicalWiredNic)
            .Select(n =>
            {
                var props = n.GetIPProperties();
                var v4 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
                var gw = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address))?.Address.ToString();
                var bc = ComputeBroadcast(v4?.Address, v4?.IPv4Mask);
                return new Nic(n.Name, n.Description, string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))), v4?.Address.ToString(), gw, bc);
            })
            .OrderByDescending(n => n.Gateway is not null) // prioritize the adapter that actually reaches the router
            .ToList();
        var fast = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0) is int v ? v : 0;
        // fast startup is a partial hibernation: with hibernation off (powercfg /h off) it never happens, whatever HiberbootEnabled says
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 1) is 0) fast = 0;
        // Get-NetAdapterPowerManagement fails on some drivers (I225-V: "device not functioning"): read the driver's own keywords instead
        var psTask = RunArgsAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
            "Get-NetAdapter -Physical | Get-NetAdapterAdvancedProperty -ErrorAction SilentlyContinue | Where-Object RegistryKeyword -match 'Wake|WOL|GreenEthernet|PowerSaving|EEE|SpeedDuplex|EnablePME|IdleRestriction|DeviceSleepOnDisconnect' | " +
            "Select-Object @{n='adapter';e={$_.Name}},@{n='name';e={$_.DisplayName}},@{n='value';e={$_.DisplayValue}},@{n='keyword';e={$_.RegistryKeyword}},@{n='raw';e={$_.RegistryValue -join ','}} | ConvertTo-Json -Compress"], ct);
        var armedTask = RunArgsAsync("powercfg.exe", ["/devicequery", "wake_armed"], ct);
        await Task.WhenAll(psTask, armedTask);
        var json = psTask.Result.Output.Trim();
        List<Adapter> adapters = [];
        try
        {
            if (json.Length > 0 && json != "null")
                adapters = json.StartsWith('[')
                    ? (JsonSerializer.Deserialize<List<Adapter>>(json) ?? []).Where(a => a is not null).ToList()
                    : JsonSerializer.Deserialize<Adapter>(json) is { } single ? [single] : [];
        }
        catch (JsonException) { }
        var armed = armedTask.Result is (0, var o) ? o.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
        string? board = null;
        try
        {
            using var s = new ManagementObjectSearcher("select Manufacturer, Product from Win32_BaseBoard");
            using var results = s.Get();
            foreach (var b in results) using (b) board = $"{b["Manufacturer"]} {b["Product"]}".Trim();
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException) { }
        return new Probe(nics, fast, adapters, armed, board);
    }

    static string? S5Keyword(Probe p, Nic nic) =>
        p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && S5Keywords.Contains(a.keyword, StringComparer.OrdinalIgnoreCase))?.keyword;

    /// The setting's current value as the fix command writes it ("1"/"0"), or null when this NIC does not have it.
    static string? Current(Probe p, string id, Nic? nic) => id switch
    {
        "magic" when nic is not null => p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && a.keyword == "*WakeOnMagicPacket")?.raw,
        "s5" when nic is not null => p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && S5Keywords.Contains(a.keyword, StringComparer.OrdinalIgnoreCase))?.raw,
        "speed" when nic is not null => p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && a.keyword == "*SpeedDuplex")?.raw,
        "pme" when nic is not null => p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && a.keyword.Equals("EnablePME", StringComparison.OrdinalIgnoreCase))?.raw,
        "armed" when nic is not null => p.Armed is null ? null : p.Armed.Any(d => d.Equals(nic.Description, StringComparison.OrdinalIgnoreCase)) ? "1" : "0",
        "faststartup" => p.FastStartup.ToString(),
        _ => null,
    };

    static string Label(string id) => id switch
    {
        "ethernet" => "Wired connection",
        "magic" => "Wake with Magic Packet",
        "s5" => "Wake from powered off",
        "pme" => "PCIe Power Management (PME)",
        "speed" => "Link speed & duplex",
        "armed" => "Adapter allowed to wake the PC",
        "faststartup" => "Windows Fast Startup",
        "eee" => "Energy-efficient Ethernet",
        "bios" => "BIOS settings",
        "router" => "Wake on LAN in the router",
        "vpn" => "Router access from outside home",
        _ => id,
    };

    static object State(Db db, Probe p)
    {
        var nic = p.Nics.FirstOrDefault();
        var done = Manual(db);
        var checks = new List<Check>();
        void Add(string id, string state, EventText detail, bool fix = false) => checks.Add(new Check(id, Label(id), state, detail.ToString(), fix ? id : null, state == "ok" && db.Get("wake_prev_" + id) is not null, detail.Parts));

        if (nic is null)
            Add("ethernet", "fail", "No active wired network adapter. Wake on LAN only works over cable: Wi-Fi is off when the PC sleeps.");
        else
        {
            Add("ethernet", "ok", $"{nic.Description}, MAC {nic.Mac}{(nic.Ip is null ? "" : ", IP " + nic.Ip)}");
            var magic = Current(p, "magic", nic);
            Add("magic", magic switch { "1" => "ok", null => "unknown", _ => "fail" },
                magic switch { "1" => "The adapter wakes with the Magic Packet.", null => "The driver does not expose this setting: check it in Device Manager.", _ => "The adapter ignores the Magic Packet. Fixing it interrupts the network for a few seconds." },
                fix: magic is "0");
            var s5 = Current(p, "s5", nic);
            Add("s5", s5 switch { "1" => "ok", null => "unknown", _ => "fail" },
                s5 switch { "1" => "The adapter keeps listening while the PC is off.", null => "The driver has no separate setting for the PC being off: the BIOS setting counts.", _ => "With the PC off the adapter does not listen: it only wakes from sleep. Fixing it interrupts the network for a few seconds." },
                fix: s5 is "0");
            var armed = Current(p, "armed", nic);
            Add("armed", armed switch { "1" => "ok", null => "unknown", _ => "fail" },
                armed switch { "1" => "Windows allows the adapter to wake the PC.", null => "Could not read the devices allowed to wake the PC.", _ => "Windows does not allow the adapter to wake the PC from sleep." },
                fix: armed is "0");
            var pme = Current(p, "pme", nic);
            if (pme is not null)
                Add("pme", pme == "1" ? "ok" : "fail",
                    pme == "1" ? "Enabled." : "EnablePME is off: the network adapter cannot signal the motherboard to wake from sleep or shutdown. Fixing it interrupts the network for a few seconds.",
                    fix: pme == "0");
            var speed = p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && a.keyword == "*SpeedDuplex");
            if (speed is not null && speed.raw != "0")
                Add("speed", "warn",
                    $"\"{speed.name}\" is forced to {speed.value} instead of Auto Negotiation: on 2.5G/10G adapters (such as Intel I225-V), forcing a fixed link speed can prevent the adapter from negotiating a 10/100 Mbps Wake on LAN standby link in sleep or shutdown. Fixing it resets the network for a few seconds.",
                    fix: true);
            else if (db.Get("wake_prev_speed") is not null) Add("speed", "ok", "On Auto Negotiation."); // changed from here: keeps the way back
            var eee = p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && Regex.IsMatch(a.keyword, "EEE|GreenEthernet", RegexOptions.IgnoreCase));
            Add("eee", eee is null ? "ok" : eee.raw == "0" ? "ok" : "warn",
                eee is null ? "The adapter does not use energy-efficient Ethernet." : eee.raw == "0" ? "Off." : (EventText)$"\"{eee.name}\" is on: with some routers the connection drops when the PC sleeps. If the test fails, turn it off in Device Manager.");
        }
        Add("faststartup", p.FastStartup == 1 ? "warn" : "ok",
            p.FastStartup == 1 ? "Fast Startup is on: shutting down from the Start menu puts the PC in a state where Wake on LAN often doesn't work. From sleep it still works." : "Off: shutdown is complete.",
            fix: p.FastStartup == 1);

        var asus = p.Board?.StartsWith("ASUS", StringComparison.OrdinalIgnoreCase) == true;
        Add("bios", done.Contains("bios") ? "ok" : "manual", asus
            ? (EventText)$"Motherboard {p.Board}. At startup press Delete to enter the BIOS, then Advanced Mode (F7) › Advanced › APM Configuration: \"Power On By PCI-E\" set to Enabled and \"ErP Ready\" set to Disabled. Save with F10."
            : $"Motherboard {p.Board ?? "not recognized"}. In the BIOS/UEFI, turn on wake from network (Wake on LAN, \"Power On By PCI-E\" or similar) and turn off ErP/EuP or \"Deep Sleep\".");
        Add("router", done.Contains("router") ? "ok" : "manual",
            $"Open the FRITZ!Box (http://fritz.box) › Home Network › Network, edit this PC (MAC {nic?.Mac ?? "–"}): the router can then wake it with Wake on LAN. Also turn on \"Always assign this network device the same IPv4 address\".");
        Add("vpn", done.Contains("vpn") ? "ok" : "manual",
            "From outside home, the FRITZ!Box only opens from the home network: in FRITZ!Box › Internet › Permit access › VPN (WireGuard), add the phone and import the configuration into the WireGuard app. With the VPN on, open http://fritz.box and turn on the PC.");

        var tests = Tests(db).ToDictionary(kv => kv.Key, kv => Evaluate(kv.Key, kv.Value, nic, db));
        // "ready" only once a real test proved it: the checks alone cannot see the BIOS or the router
        var proven = tests.Values.Any(t => t.Result == "ok" || t.Confirmed);
        var overall = checks.Any(c => c.State == "fail") ? "blocked" : checks.Any(c => c.State is "manual" or "warn" or "unknown") ? "partial" : proven ? "ready" : "unverified";
        return new
        {
            overall,
            nic,
            checks,
            tests,
        };
    }

    static HashSet<string> Manual(Db db)
    {
        if (db.Get("wake_manual") is not { } j) return [];
        try { return JsonSerializer.Deserialize<HashSet<string>>(j) ?? []; }
        catch (JsonException) { return []; }
    }

    static Dictionary<string, Test> Tests(Db db)
    {
        var d = new Dictionary<string, Test>();
        foreach (var k in new[] { "sleep", "shutdown" })
            if (db.Get("wake_test_" + k) is { } j)
                try { if (JsonSerializer.Deserialize<Test>(j, Hub.Json) is { } t) d[k] = t; }
                catch (JsonException) { }
        return d;
    }

    /// Fills in a pending test's result once the PC is back; results are stored so the event log is read once.
    static Test Evaluate(string kind, Test t, Nic? nic, Db db)
    {
        if (t.Result != "pending") return t;
        var started = DateTimeOffset.FromUnixTimeMilliseconds(t.Started);
        Test? done = null;
        if (kind == "sleep")
        {
            if (LastWakeSource(started) is { } src) done = t with { Result = IsNic(src, nic) ? "ok" : IsUnknown(src) ? "unknown" : "other", Source = src };
        }
        else
        {
            // back online after the test shutdown: compare actual Windows OS boot time (not service restart time) against test start.
            done = EvaluateShutdown(t, DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64));
        }
        if (done is null) return t;
        db.Set("wake_test_" + kind, JsonSerializer.Serialize(done, Hub.Json));
        return done;
    }

    internal static Test? EvaluateShutdown(Test t, DateTimeOffset osBootUtc)
    {
        var started = DateTimeOffset.FromUnixTimeMilliseconds(t.Started);
        return osBootUtc > started ? t with { Result = osBootUtc - started < TimeSpan.FromMinutes(30) ? "online" : "late" } : null;
    }

    /// Proof only if Windows names the wired adapter itself: a generic "Network"/"LAN" match would also accept a Wi-Fi adapter ("WLAN").
    internal static bool IsNic(string src, Nic? nic) =>
        nic is not null && (src.Contains(nic.Description, StringComparison.OrdinalIgnoreCase) || src.Equals(nic.Name, StringComparison.OrdinalIgnoreCase));

    static bool IsUnknown(string src) => src.Length == 0 || Regex.IsMatch(src, "^(Unknown|Sconosciut[oa]|Non noto)$", RegexOptions.IgnoreCase);

    /// Wake source of the first wake after `after` (Power-Troubleshooter event 1), "" when Windows does not know, null when none yet.
    static string? LastWakeSource(DateTimeOffset after)
    {
        try
        {
            var q = new EventLogQuery("System", PathType.LogName,
                $"*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1 and TimeCreated[@SystemTime>='{after.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}']]]");
            using var r = new EventLogReader(q);
            using var e = r.ReadEvent();
            return e is null ? null : ParseWakeSource(e.FormatDescription() ?? "") ?? "";
        }
        catch (EventLogException) { return null; }
    }

    /// "Origine attivazione: …" (Italian) or "Wake Source: …" (English) from the event message.
    public static string? ParseWakeSource(string message)
    {
        var m = Regex.Match(message, @"^\s*(?:Origine attivazione|Wake Source)\s*:\s*(.*?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        // "Device -Intel(R) Ethernet…" / "Dispositivo -…": keep the device name
        return Regex.Replace(m.Groups[1].Value, @"^(Device|Dispositivo)\s*-\s*", "", RegexOptions.IgnoreCase);
    }

    /// Builds a standard 102-byte Wake-on-LAN Magic Packet (6 × 0xFF followed by 16 repetitions of the 6-byte MAC).
    public static (byte[] Packet, string NormalizedMac) BuildMagicPacket(string mac)
    {
        var hex = Regex.Replace(mac.Trim(), "[:\\-.\\s]", "");
        if (hex.Length != 12 || !Regex.IsMatch(hex, "^[0-9A-Fa-f]{12}$"))
            throw new ArgumentException("Invalid MAC address (expected 6 hex octets like AA:BB:CC:DD:EE:FF)");
        var bytes = Convert.FromHexString(hex);
        var packet = new byte[102];
        packet.AsSpan(0, 6).Fill(0xFF);
        for (var i = 0; i < 16; i++) bytes.CopyTo(packet.AsSpan(6 + i * 6, 6));
        return (packet, string.Join(":", bytes.Select(b => b.ToString("X2"))));
    }

    /// Allows only RFC1918 private LAN IPv4 addresses, link-local, or limited broadcast 255.255.255.255.
    public static bool IsPrivateOrBroadcastIpv4(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return IPAddress.Broadcast.Equals(ip)
            || b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }

    static List<string> SendMagicPacket(byte[] packet, IPAddress target, int port, IPAddress? bindIp = null)
    {
        var targets = new List<string> { target.ToString() };
        using var udp = bindIp is not null ? new UdpClient(new IPEndPoint(bindIp, 0)) : new UdpClient();
        udp.EnableBroadcast = true;
        udp.Send(packet, packet.Length, new IPEndPoint(target, port));
        if (!IPAddress.Broadcast.Equals(target))
        {
            udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, port));
            targets.Add(IPAddress.Broadcast.ToString());
        }
        return targets;
    }

    /// The command that sets one setting to `value` ("1"/"0", or the saved previous value on undo).
    public static (string Exe, string[] Args) FixCommand(string id, string adapter, string nicDescription, string value, string? s5Keyword = null)
    {
        if (!Regex.IsMatch(value, "^[0-9]{1,5}$")) throw new ArgumentException("value");
        // PowerShell single-quoted literal: ' and the typographic ‘ ’ ‚ ‛ all end it, each is escaped by doubling
        static string Q(string s) => "'" + Regex.Replace(s, "['‘’‚‛]", "$0$0") + "'";
        var keyword = id switch
        {
            "magic" => "*WakeOnMagicPacket",
            "s5" => S5Keywords.Contains(s5Keyword ?? "", StringComparer.OrdinalIgnoreCase) ? s5Keyword! : "WakeOnMagicPacketFromS5",
            "speed" => "*SpeedDuplex",
            "pme" => "EnablePME",
            _ => null,
        };
        if (keyword is not null)
            return ("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
                $"Set-NetAdapterAdvancedProperty -Name {Q(adapter)} -RegistryKeyword {Q(keyword)} -RegistryValue {Q(value)} -ErrorAction Stop"]);
        return id switch
        {
            "armed" => ("powercfg.exe", [value == "1" ? "/deviceenablewake" : "/devicedisablewake", nicDescription]),
            "faststartup" => ("reg.exe", ["add", @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "/v", "HiberbootEnabled", "/t", "REG_DWORD", "/d", value, "/f"]),
            _ => throw new ArgumentException("id"),
        };
    }

    static Task<(int Code, string Output)> RunArgsAsync(string exe, string[] args, CancellationToken ct = default) =>
        Proc.RunAsync(exe, args, timeoutMs: 30_000, ct: ct);
}
