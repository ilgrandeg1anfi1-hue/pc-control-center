using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Pcc.Core;

/// The service's port is reserved in Windows (a persistent TCP port reservation, the mechanism behind `netsh int ipv4 show
/// excludedportrange`). Without it a local user could listen on 127.0.0.1:47100 while the service is stopped (manual start, update,
/// crash) and collect the password and 2FA code that `tailscale serve` forwards from the phone. With it no process can bind the
/// port, on IPv4, IPv6 or the wildcard, whatever the start order: only an administrator process that associates the reservation's
/// token may. The token itself is no secret (any user can look it up); the association is what Windows limits to administrators.
/// Measured on Windows 11 26300: non-admin bind → WSAEACCES (v4, v6, any), non-admin associate → WSAEACCES, SYSTEM/admin → bound.
public static class PortGuard
{
    [DllImport("iphlpapi.dll")] static extern uint CreatePersistentTcpPortReservation(ushort start, ushort count, out ulong token);
    [DllImport("iphlpapi.dll")] static extern uint LookupPersistentTcpPortReservation(ushort start, ushort count, out ulong token);
    [DllImport("iphlpapi.dll")] static extern uint DeletePersistentTcpPortReservation(ushort start, ushort count);

    const int SioAssociatePortReservation = unchecked((int)0x98000066); // _WSAIOW(IOC_VENDOR, 102); 100 is the acquire IOCTL

    static ushort Net(int port) => (ushort)IPAddress.HostToNetworkOrder((short)port); // the API takes the port in network order

    public static ulong? Token(int port) => LookupPersistentTcpPortReservation(Net(port), 1, out var t) == 0 ? t : null;

    /// Reserves the port for good (administrators only): 0, or a Win32 error.
    public static uint Reserve(int port) => Token(port) is not null ? 0 : CreatePersistentTcpPortReservation(Net(port), 1, out _);

    public static void Release(int port) => DeletePersistentTcpPortReservation(Net(port), 1);

    /// Someone is listening on the port now (bound before the reservation existed, or an administrator's process).
    public static bool InUse(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    /// Kestrel's listen socket in the service: tied to the reservation (made now if missing: the service runs as SYSTEM).
    /// Fails, and the service with it, rather than listening on a port others could take.
    public static Socket Bind(EndPoint endpoint)
    {
        var ep = (IPEndPoint)endpoint;
        if (Reserve(ep.Port) is not 0 and var e) throw new InvalidOperationException($"Port {ep.Port} could not be reserved (Windows error {e})");
        var token = Token(ep.Port) ?? throw new InvalidOperationException($"Port {ep.Port}: reservation not found");
        var s = new Socket(ep.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            s.IOControl(SioAssociatePortReservation, BitConverter.GetBytes(token), null); // before bind, as Windows requires
            s.Bind(ep);
            return s;
        }
        catch { s.Dispose(); throw; }
    }
}
