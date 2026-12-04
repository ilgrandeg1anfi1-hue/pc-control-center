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
}
