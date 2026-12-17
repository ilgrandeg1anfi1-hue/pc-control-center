using Pcc.Power;

public class WakeTests
{
    // real message from this PC (Italian Windows), date marks included
    const string It = "Il sistema è stato riattivato dalla modalità basso consumo.\r\n\r\nDurata sospensione: ‎2026‎-‎11‎-‎27T22:26:58.979080900Z\r\nData e ora attivazione: ‎2026‎-‎11‎-‎28T13:39:44.200989000Z\r\n\r\nOrigine attivazione: Unknown";
    const string En = "The system has returned from a low power state.\r\n\r\nSleep Time: 2026-11-27T22:26:58.979Z\r\nWake Time: 2026-11-28T13:39:44.200Z\r\n\r\nWake Source: Device -Intel(R) Ethernet Controller (3) I225-V";

    [Fact]
    public void Parses_wake_source_in_italian_and_english()
    {
        Assert.Equal("Unknown", Wake.ParseWakeSource(It));
        Assert.Equal("Intel(R) Ethernet Controller (3) I225-V", Wake.ParseWakeSource(En));
        Assert.Equal("Pulsante di alimentazione", Wake.ParseWakeSource("Origine attivazione: Dispositivo -Pulsante di alimentazione"));
        Assert.Null(Wake.ParseWakeSource("something else"));
    }

    [Fact]
    public void Fix_commands_are_built_as_argument_lists()
    {
        var (exe, args) = Wake.FixCommand("magic", "Ethernet 'casa'", "Intel(R) Ethernet Controller (3) I225-V", "1");
        Assert.Equal("powershell.exe", exe);
        Assert.Equal("Set-NetAdapterAdvancedProperty -Name 'Ethernet ''casa''' -RegistryKeyword '*WakeOnMagicPacket' -RegistryValue '1' -ErrorAction Stop", args[^1]);

        Assert.Contains("'WakeOnMagicPacketFromS5'", Wake.FixCommand("s5", "Ethernet", "x", "0").Args[^1]);

        var armed = Wake.FixCommand("armed", "Ethernet", "Intel(R) Ethernet Controller (3) I225-V", "1");
        Assert.Equal("powercfg.exe", armed.Exe);
        Assert.Equal(["/deviceenablewake", "Intel(R) Ethernet Controller (3) I225-V"], armed.Args);
        Assert.Equal("/devicedisablewake", Wake.FixCommand("armed", "Ethernet", "x", "0").Args[0]);

        var fs = Wake.FixCommand("faststartup", "Ethernet", "x", "0");
        Assert.Equal("reg.exe", fs.Exe);
        Assert.Equal(["add", @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "/v", "HiberbootEnabled", "/t", "REG_DWORD", "/d", "0", "/f"], fs.Args);
    }

    [Fact]
    public void Fix_escapes_every_quote_powershell_accepts()
    {
        // PowerShell also closes a single-quoted string on ‘ ’ ‚ ‛: each must be doubled, or the rest runs as code (as SYSTEM)
        var cmd = Wake.FixCommand("magic", "a’; Restart-Computer; ‘", "x", "1").Args[^1];
        Assert.StartsWith("Set-NetAdapterAdvancedProperty -Name 'a’’; Restart-Computer; ‘‘' ", cmd);
    }

    [Fact]
    public void Only_the_wired_adapter_counts_as_wake_on_lan()
    {
        var nic = new Wake.Nic("Ethernet", "Intel(R) Ethernet Controller (3) I225-V", "00-11-22-33-44-55", null);
        Assert.True(Wake.IsNic("Intel(R) Ethernet Controller (3) I225-V", nic));
        Assert.False(Wake.IsNic("Intel(R) Wi-Fi 6E AX211 Wireless Network Adapter", nic));
        Assert.False(Wake.IsNic("WLAN", nic));
        Assert.False(Wake.IsNic("Realtek Ethernet", null));
    }

    [Fact]
    public void Fix_rejects_unknown_ids_and_non_numeric_values()
    {
        Assert.Throws<ArgumentException>(() => Wake.FixCommand("eee", "Ethernet", "x", "1"));
        Assert.Throws<ArgumentException>(() => Wake.FixCommand("magic", "Ethernet", "x", "1; Restart-Computer"));
    }

    [Fact]
    public void Fix_supports_speed_pme_and_vendor_s5_keywords()
    {
        Assert.Contains("'*SpeedDuplex' -RegistryValue '0'", Wake.FixCommand("speed", "Ethernet", "x", "0").Args[^1]);
        Assert.Contains("'EnablePME' -RegistryValue '1'", Wake.FixCommand("pme", "Ethernet", "x", "1").Args[^1]);
        Assert.Contains("'S5WakeOnLan' -RegistryValue '1'", Wake.FixCommand("s5", "Ethernet", "x", "1", "S5WakeOnLan").Args[^1]);
        // Untrusted keyword falls back to default
        Assert.Contains("'WakeOnMagicPacketFromS5'", Wake.FixCommand("s5", "Ethernet", "x", "1", "Evil;Key").Args[^1]);
    }

    [Fact]
    public void Magic_packet_is_102_bytes_with_6_ff_and_16_mac_repeats()
    {
        var (pkt, norm) = Wake.BuildMagicPacket("24-4b-fe-50-7f-2a");
        Assert.Equal("24:4B:FE:50:7F:2A", norm);
        Assert.Equal(102, pkt.Length);
        for (var i = 0; i < 6; i++) Assert.Equal(0xFF, pkt[i]);
        byte[] expectedMac = [0x24, 0x4B, 0xFE, 0x50, 0x7F, 0x2A];
        for (var r = 0; r < 16; r++)
            Assert.Equal(expectedMac, pkt.AsSpan(6 + r * 6, 6).ToArray());

        Assert.Throws<ArgumentException>(() => Wake.BuildMagicPacket("not-a-mac"));
        Assert.Throws<ArgumentException>(() => Wake.BuildMagicPacket("24:4B:FE:50:7F"));
    }

    [Fact]
    public void Broadcast_and_private_lan_ip_validation()
    {
        Assert.Equal("192.168.178.255", Wake.ComputeBroadcast(System.Net.IPAddress.Parse("192.168.178.118"), System.Net.IPAddress.Parse("255.255.255.0")));
        Assert.Equal("10.0.255.255", Wake.ComputeBroadcast(System.Net.IPAddress.Parse("10.0.1.5"), System.Net.IPAddress.Parse("255.255.0.0")));
        Assert.True(Wake.IsPrivateOrBroadcastIpv4(System.Net.IPAddress.Parse("192.168.178.255")));
        Assert.True(Wake.IsPrivateOrBroadcastIpv4(System.Net.IPAddress.Parse("255.255.255.255")));
        Assert.True(Wake.IsPrivateOrBroadcastIpv4(System.Net.IPAddress.Parse("10.0.0.255")));
        Assert.False(Wake.IsPrivateOrBroadcastIpv4(System.Net.IPAddress.Parse("8.8.8.8")));
        Assert.False(Wake.IsPrivateOrBroadcastIpv4(System.Net.IPAddress.Parse("212.124.175.119")));
        Assert.False(Wake.IsPrivateOrBroadcastIpv4(System.Net.IPAddress.Parse("127.0.0.1")));
    }
}
