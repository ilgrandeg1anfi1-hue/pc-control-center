using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Net.NetworkInformation;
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
    public record Check(string Id, string Label, string State, string Detail, string? Fix = null);
    public record Nic(string Name, string Description, string Mac, string? Ip);
    public record Adapter(string adapter, string name, string value, string keyword, string raw);
    public record Test(long Started, string Result = "pending", string? Source = null, bool Confirmed = false);

    /// What the PC reports; slow (PowerShell, powercfg), so cached for 60 s.
    sealed record Probe(List<Nic> Nics, int FastStartup, List<Adapter> Adapters, string[]? Armed, string? Board);

    static readonly string[] ManualIds = ["bios", "router", "vpn"];
    static readonly string[] Fixable = ["magic", "s5", "armed", "faststartup"];
    static readonly Lock CacheGate = new();
    static (DateTime At, Probe P)? _cache;

    public static void Map(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/power/wake", () => State(db, Get()));

        app.MapPost("/api/power/wake/manual", (ManualReq r) =>
        {
            if (!ManualIds.Contains(r.Id)) return Results.BadRequest(new { error = "Invalid step" });
            var done = Manual(db);
            if (r.Done) done.Add(r.Id); else done.Remove(r.Id);
            db.Set("wake_manual", JsonSerializer.Serialize(done));
            return Results.Ok(State(db, Get()));
        });

        app.MapPost("/api/power/wake/fix", (FixReq r) =>
        {
            if (!Fixable.Contains(r.Id)) return Results.BadRequest(new { error = "This setting can't be changed from here" });
            var p = Get(force: true);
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
                target = r.Id == "faststartup" ? "0" : "1";
                if (before == target) return Results.Ok(State(db, p)); // already right: nothing to run
                if (before is null) return Results.BadRequest(new { error = "Setting not available on this network adapter" });
            }
            var (exe, args) = FixCommand(r.Id, nic?.Name ?? "", nic?.Description ?? "", target);
            var (code, output) = RunArgs(exe, args);
            if (code != 0) return Results.Json(new { error = $"The command failed ({code}): {output.Trim()}" }, statusCode: 502);
            // Set-NetAdapterAdvancedProperty resets the NIC link for 2-5 s: retry briefly until the adapter comes back up
            p = Get(force: true);
            var after = Current(p, r.Id, p.Nics.FirstOrDefault(n => nic is not null && n.Name == nic.Name) ?? nic);
            if (r.Id is "magic" or "s5")
                for (var i = 0; i < 10 && (p.Nics.Count == 0 || after != target); i++)
                {
                    Thread.Sleep(500);
                    p = Get(force: true);
                    after = Current(p, r.Id, p.Nics.FirstOrDefault(n => nic is not null && n.Name == nic.Name) ?? nic);
                }
            if (after != target) return Results.Json(new { error = "The command ran but the setting did not change" }, statusCode: 502);
            if (r.Undo) db.Set(key, null);
            else if (db.Get(key) is null) db.Set(key, before); // keep the original value across repeated fixes
            events.Add("warn", "power", $"Wake on LAN: {Label(r.Id)} {(r.Undo ? "restored" : "changed")} (was {before ?? "–"}, now {after})");
            return Results.Ok(State(db, p));
        }).RequireConfirm();

        app.MapPost("/api/power/wake/test", (TestReq r) =>
        {
            if (r.Kind is not ("sleep" or "shutdown")) return Results.BadRequest(new { error = "Invalid test" });
            if (r.Kind == "sleep" && !PowerApi.CanSleep()) return Results.BadRequest(new { error = "This PC does not support sleep" });
            db.Set("wake_test_" + r.Kind, JsonSerializer.Serialize(new Test(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), Hub.Json));
            events.Add("warn", "power", r.Kind == "sleep" ? "Wake on LAN test: sleep in 3 seconds" : "Wake on LAN test: shutdown in 5 seconds");
            if (r.Kind == "sleep") PowerApi.Suspend(false, m => { db.Set("wake_test_sleep", null); events.Add("warn", "power", "Wake on LAN test cancelled: " + m); }, 3000);
            else if (PowerApi.Shutdown("/s", 5) is { } error) { db.Set("wake_test_shutdown", null); return Results.Json(new { error }, statusCode: 500); }
            return Results.Ok();
        }).RequireConfirm();

        // the user says the PC really came back from the router (Windows often cannot tell the wake source)
        app.MapPost("/api/power/wake/confirm", (TestReq r) =>
        {
            if (r.Kind is not ("sleep" or "shutdown") || Tests(db).GetValueOrDefault(r.Kind) is not { } t || t.Result == "pending") return Results.BadRequest(new { error = "No completed test to confirm" });
            db.Set("wake_test_" + r.Kind, JsonSerializer.Serialize(t with { Confirmed = true }, Hub.Json));
            events.Add("info", "power", "Wake on LAN confirmed working");
            return Results.Ok(State(db, Get()));
        });
    }

    static Probe Get(bool force = false)
    {
        lock (CacheGate)
        {
            if (!force && _cache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromSeconds(60)) return c.P;
            var p = Read();
            _cache = (DateTime.UtcNow, p);
            return p;
        }
    }

    static Probe Read()
    {
        var nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                && n.OperationalStatus == OperationalStatus.Up && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                && n.GetIPProperties().UnicastAddresses.Count > 0 && !n.Description.Contains("Filter-", StringComparison.OrdinalIgnoreCase))
            .Select(n => new Nic(n.Name, n.Description, string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                n.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString()))
            .ToList();
        var fast = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0) is int v ? v : 0;
        // fast startup is a partial hibernation: with hibernation off (powercfg /h off) it never happens, whatever HiberbootEnabled says
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 1) is 0) fast = 0;
        // Get-NetAdapterPowerManagement fails on some drivers (I225-V: "device not functioning"): read the driver's own keywords instead
        var json = RunArgs("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
            "Get-NetAdapter -Physical | Get-NetAdapterAdvancedProperty -ErrorAction SilentlyContinue | Where-Object RegistryKeyword -match 'Wake|WOL|GreenEthernet|PowerSaving|EEE' | " +
            "Select-Object @{n='adapter';e={$_.Name}},@{n='name';e={$_.DisplayName}},@{n='value';e={$_.DisplayValue}},@{n='keyword';e={$_.RegistryKeyword}},@{n='raw';e={$_.RegistryValue -join ','}} | ConvertTo-Json -Compress"]).Output.Trim();
        List<Adapter> adapters = [];
        try
        {
            if (json.Length > 0 && json != "null")
                adapters = json.StartsWith('[')
                    ? (JsonSerializer.Deserialize<List<Adapter>>(json) ?? []).Where(a => a is not null).ToList()
                    : JsonSerializer.Deserialize<Adapter>(json) is { } single ? [single] : [];
        }
        catch (JsonException) { }
        var armed = RunArgs("powercfg.exe", ["/devicequery", "wake_armed"]) is (0, var o) ? o.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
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

    /// The setting's current value as the fix command writes it ("1"/"0"), or null when this NIC does not have it.
    static string? Current(Probe p, string id, Nic? nic) => id switch
    {
        "magic" when nic is not null => p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && a.keyword == "*WakeOnMagicPacket")?.raw,
        "s5" when nic is not null => p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && a.keyword == "WakeOnMagicPacketFromS5")?.raw,
        "armed" when nic is not null => p.Armed is null ? null : p.Armed.Any(d => d.Equals(nic.Description, StringComparison.OrdinalIgnoreCase)) ? "1" : "0",
        "faststartup" => p.FastStartup.ToString(),
        _ => null,
    };

    static string Label(string id) => id switch
    {
        "ethernet" => "Wired connection",
        "magic" => "Wake with Magic Packet",
        "s5" => "Wake from powered off",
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
        void Add(string id, string state, string detail, bool fix = false) => checks.Add(new Check(id, Label(id), state, detail, fix ? id : null));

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
            var eee = p.Adapters.FirstOrDefault(a => a.adapter == nic.Name && Regex.IsMatch(a.keyword, "EEE|GreenEthernet", RegexOptions.IgnoreCase));
            Add("eee", eee is null ? "ok" : eee.raw == "0" ? "ok" : "warn",
                eee is null ? "The adapter does not use energy-efficient Ethernet." : eee.raw == "0" ? "Off." : $"\"{eee.name}\" is on: with some routers the connection drops when the PC sleeps. If the test fails, turn it off in Device Manager.");
        }
        Add("faststartup", p.FastStartup == 1 ? "warn" : "ok",
            p.FastStartup == 1 ? "Fast Startup is on: shutting down from the Start menu puts the PC in a state where Wake on LAN often doesn't work. From sleep it still works." : "Off: shutdown is complete.",
            fix: p.FastStartup == 1);

        var asus = p.Board?.StartsWith("ASUS", StringComparison.OrdinalIgnoreCase) == true;
        Add("bios", done.Contains("bios") ? "ok" : "manual", asus
            ? $"Motherboard {p.Board}. At startup press Delete to enter the BIOS, then Advanced Mode (F7) › Advanced › APM Configuration: \"Power On By PCI-E\" set to Enabled and \"ErP Ready\" set to Disabled. Save with F10."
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
            // back online after the test shutdown: this process started after it. Windows does not record what powered the PC on.
            using var self = Process.GetCurrentProcess();
            var boot = new DateTimeOffset(self.StartTime.ToUniversalTime());
            if (boot > started) done = t with { Result = boot - started < TimeSpan.FromMinutes(30) ? "online" : "late" };
        }
        if (done is null) return t;
        db.Set("wake_test_" + kind, JsonSerializer.Serialize(done, Hub.Json));
        return done;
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

    /// The command that sets one setting to `value` ("1"/"0", or the saved previous value on undo).
    public static (string Exe, string[] Args) FixCommand(string id, string adapter, string nicDescription, string value)
    {
        if (!Regex.IsMatch(value, "^[0-9]{1,5}$")) throw new ArgumentException("value");
        // PowerShell single-quoted literal: ' and the typographic ‘ ’ ‚ ‛ all end it, each is escaped by doubling
        static string Q(string s) => "'" + Regex.Replace(s, "['‘’‚‛]", "$0$0") + "'";
        return id switch
        {
            "magic" or "s5" => ("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
                $"Set-NetAdapterAdvancedProperty -Name {Q(adapter)} -RegistryKeyword {Q(id == "magic" ? "*WakeOnMagicPacket" : "WakeOnMagicPacketFromS5")} -RegistryValue {Q(value)} -ErrorAction Stop"]),
            "armed" => ("powercfg.exe", [value == "1" ? "/deviceenablewake" : "/devicedisablewake", nicDescription]),
            "faststartup" => ("reg.exe", ["add", @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "/v", "HiberbootEnabled", "/t", "REG_DWORD", "/d", value, "/f"]),
            _ => throw new ArgumentException("id"),
        };
    }

    static (int Code, string Output) RunArgs(string exe, string[] args) => Proc.Run(exe, args);
}
