using System.Net;
using Pcc.Auth;
using Pcc.Core;

public class NodeTests
{
    [Fact]
    public void Session_is_checked_against_the_tailscale_node_of_the_address()
    {
        var calls = new List<string>();
        Nodes.Whois = ip => { calls.Add(ip); return ip switch { "100.64.7.1" or "fd7a:115c:a1e0::71" => "nodeA", "100.64.7.2" => "nodeB", _ => null }; };

        Assert.True(Nodes.Matches("nodeA", "100.64.7.1"));
        Assert.True(Nodes.Matches("nodeA", "fd7a:115c:a1e0::71"));  // same device over IPv6
        Assert.False(Nodes.Matches("nodeA", "100.64.7.2"));         // cookie replayed from another device
        Assert.Null(Nodes.Matches("nodeA", "100.64.7.3"));          // whois failed: allowed by the gate
        Assert.False(Nodes.Matches("nodeA", "127.0.0.1"));          // a device's cookie copied to a process on the PC itself
        Assert.True(Nodes.Matches(null, "127.0.0.1"));              // signed in on the PC: unbound
        Assert.True(Nodes.Matches(null, "100.64.7.2"));             // unbound session: not checked
        Assert.Null(Nodes.Of("::1"));

        calls.Clear();
        Nodes.Matches("nodeA", "100.64.7.1");
        Nodes.Matches("nodeA", "100.64.7.3");
        Assert.Empty(calls); // answers and failures are cached
    }

    [Fact]
    public void Session_keeps_its_node_and_old_databases_get_the_column()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.db");
        var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=false");
        old.Open();
        Db.Exec(old, "create table sessions(hash text primary key, created integer not null, last_seen integer not null, confirmed_at integer not null default 0, ip text, ua text)");
        old.Close();

        var s = new Sessions(new Db(path));
        Assert.Equal("nodeA", s.Validate(s.Create("100.64.7.1", null, "nodeA"))!.Node);
        var unbound = s.Create("127.0.0.1", null);
        Assert.Null(s.Validate(unbound)!.Node);
        s.Bind(Passwords.Sha256(unbound), "nodeB");
        s.Bind(Passwords.Sha256(unbound), "nodeC"); // the first one stays
        Assert.Equal("nodeB", s.Validate(unbound)!.Node);
        new Db(path); // the migration runs once
    }

    [Fact]
    public void Netcheck_text_report_is_parsed()
    {
        var nc = RemoteAccess.ParseNetcheck("""
            2026/12/10 19:38:50 portmap: monitor: gateway and self IP changed
            Report:
            	* Time: 2026-12-10 19:39:06.8803486+01:00
            	* UDP: true
            	* IPv4: yes, 203.0.113.7:59260
            	* IPv6: no, but OS has support
            	* MappingVariesByDestIP: false
            	* PortMapping: UPnP, NAT-PMP
            	* Nearest DERP: Frankfurt
            	* DERP latency:
            		- fra: 39.5ms  (Frankfurt)
            		- nue: 56ms    (Nuremberg)
            		- syd:         (Sydney)
            """)!;
        Assert.True(nc.Udp && nc.Ipv4 && !nc.Ipv6 && nc.NatEasy);
        Assert.Equal(["UPnP", "NAT-PMP"], nc.PortMapping);
        Assert.Equal("Frankfurt", nc.NearestDerp);
        Assert.Equal(39.5, nc.NearestMs);
        Assert.Equal("Nuremberg", nc.Regions["nue"]);
        Assert.Equal("Sydney", nc.Regions["syd"]);
        Assert.Null(RemoteAccess.ParseNetcheck("garbage"));

        var hard = RemoteAccess.ParseNetcheck("* UDP: false\n* MappingVariesByDestIP: true\n* PortMapping: \n* Nearest DERP: unknown (no response to latency probes)")!;
        Assert.False(hard.Udp || hard.NatEasy);
        Assert.Empty(hard.PortMapping);
        Assert.Null(hard.NearestDerp);
    }

    [Theory]
    [InlineData("192.168.178.50", "lan")]
    [InlineData("10.1.2.3", "lan")]
    [InlineData("172.20.0.1", "lan")]
    [InlineData("169.254.1.1", "lan")]
    [InlineData("100.70.0.1", "lan")]
    [InlineData("fe80::1", "lan")]
    [InlineData("172.32.0.1", "internet")]
    [InlineData("203.0.113.7", "internet")]
    [InlineData("2001:db8::1", "internet")]
    public void Endpoint_scope(string ip, string expected) => Assert.Equal(expected, RemoteAccess.Scope(IPAddress.Parse(ip)));
}
