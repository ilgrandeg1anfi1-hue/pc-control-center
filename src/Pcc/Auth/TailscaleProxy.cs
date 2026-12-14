using System.Net;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Connections.Features;

namespace Pcc.Auth;

/// X-Forwarded-For is believed only when tailscaled sent the request. Every client reaches the service on 127.0.0.1, so the header is
/// what tells the phone (100.x) from the PC itself: any local process could otherwise claim to be the owner's phone (its device-bound
/// session and its sign-in limits) or another device. The process at the other end of the loopback connection is looked up in the TCP
/// table and must be tailscaled: the Tailscale service's process or the tailscaled.exe it started (on Windows the service runs the
/// real one as its child; measured with 1.104: the proxy is the child). Only the service manager starts the service, and a user cannot
/// fake being its child (that needs a handle to the SYSTEM process). Parent and service PIDs are readable without admin rights, so the
/// check also works in the portable version.
public static class TailscaleProxy
{
    /// Replaced in tests, where the HTTP client is the test process.
    public static Func<HttpContext, bool> Check = Sent;

    /// Cached for the connection: tailscale serve keeps its connections open and sends many requests on each.
    public static bool Is(HttpContext ctx)
    {
        var items = ctx.Features.Get<IConnectionItemsFeature>()?.Items;
        if (items?.TryGetValue(typeof(TailscaleProxy), out var v) == true && v is bool b) return b;
        var r = Check(ctx);
        if (items is not null) items[typeof(TailscaleProxy)] = r;
        return r;
    }

    static bool Sent(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip) && ctx.Connection.LocalPort > 0
        && ctx.Connection.LocalIpAddress is { } local
        && OwnerOf(new IPEndPoint(ip, ctx.Connection.RemotePort), new IPEndPoint(local, ctx.Connection.LocalPort)) is { } pid
        && ServicePid("Tailscale") is { } svc && (pid == svc || ParentAndName(pid) is (var parent, var name) && parent == svc
            && name.Equals("tailscaled.exe", StringComparison.OrdinalIgnoreCase) && VerifyChild(pid, svc));

    static readonly string[] AllowedTailscaled = new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscaled.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tailscale", "tailscaled.exe"),
    }.Where(p => p.Length > 20).ToArray();

    /// Guards against PPID reuse and lookalike unprivileged binaries named tailscaled.exe.
    /// As SYSTEM both handles open and must match path + creation order; as non-admin, ACCESS_DENIED on the SYSTEM child is expected,
    /// whereas an unprivileged attacker owned by the same user opens cleanly and is rejected by path.
    static bool VerifyChild(int pid, int svc)
    {
        var hp = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (hp == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5; // ERROR_ACCESS_DENIED: elevated SYSTEM child from non-admin portable
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            var len = sb.Capacity;
            if (!QueryFullProcessImageName(hp, 0, sb, ref len)) return false;
            var img = sb.ToString();
            if (!AllowedTailscaled.Any(a => img.Equals(a, StringComparison.OrdinalIgnoreCase))) return false;
            var hs = OpenProcess(0x1000, false, svc);
            if (hs == IntPtr.Zero) return true;
            try
            {
                if (GetProcessTimes(hp, out var pc, out _, out _, out _) && GetProcessTimes(hs, out var sc, out _, out _, out _))
                    return pc >= sc; // a real child cannot be older than the service instance
                return false;
            }
            finally { CloseHandle(hs); }
        }
        finally { CloseHandle(hp); }
    }

    /// PID owning the client end of a TCP connection from `from` to `to`; null if not found. Addresses count as well as ports:
    /// a local user could bind 127.0.0.2 on tailscaled's source port and connect, giving a row that matches by ports alone.
    internal static int? OwnerOf(IPEndPoint from, IPEndPoint to)
    {
        var v6 = from.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        byte[] fa = from.Address.GetAddressBytes(), ta = to.Address.GetAddressBytes();
        int size = 0;
        var af = v6 ? 23 : 2;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, 4 /* TCP_TABLE_OWNER_PID_CONNECTIONS */, 0);
        if (size <= 0) return null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                var rc = GetExtendedTcpTable(buf, ref size, false, af, 4, 0);
                if (rc == 122) continue; // ERROR_INSUFFICIENT_BUFFER: the table grew meanwhile
                if (rc != 0) return null;
                var n = Marshal.ReadInt32(buf);
                // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid (6 DWORDs);
                // MIB_TCP6ROW_OWNER_PID: local addr[16], scope, local port, remote addr[16], scope, remote port, state, pid (56 bytes)
                var (rowSize, la, lp, ra, rp, pidAt) = v6 ? (56, 0, 20, 24, 44, 52) : (24, 4, 8, 12, 16, 20);
                for (var i = 0; i < n; i++)
                {
                    var row = buf + 4 + i * rowSize;
                    if (Port(Marshal.ReadInt32(row + lp)) == from.Port && Port(Marshal.ReadInt32(row + rp)) == to.Port
                        && Same(row + la, fa) && Same(row + ra, ta)) return Marshal.ReadInt32(row + pidAt);
                }
                return null;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return null;
    }

    static bool Same(IntPtr at, byte[] address)
    {
        for (var i = 0; i < address.Length; i++) if (Marshal.ReadByte(at, i) != address[i]) return false;
        return true;
    }

    static int Port(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF); // network order in the low 16 bits

    /// PID of a running service, null if stopped or missing (SERVICE_QUERY_STATUS: granted to every signed-in user).
    internal static int? ServicePid(string name)
    {
        var scm = OpenSCManager(null, null, 1 /* SC_MANAGER_CONNECT */);
        if (scm == IntPtr.Zero) return null;
        try
        {
            var svc = OpenService(scm, name, 4 /* SERVICE_QUERY_STATUS */);
            if (svc == IntPtr.Zero) return null;
            try
            {
                var buf = new byte[36]; // SERVICE_STATUS_PROCESS
                return QueryServiceStatusEx(svc, 0, buf, buf.Length, out _) && BitConverter.ToInt32(buf, 4) == 4 /* RUNNING */ ? BitConverter.ToInt32(buf, 28) : null;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    /// Parent PID and file name of a process, from a process snapshot (no handle to the process needed).
    internal static (int Parent, string Name)? ParentAndName(int pid)
    {
        var snap = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snap == new IntPtr(-1)) return null;
        try
        {
            var e = new PROCESSENTRY32 { dwSize = Marshal.SizeOf<PROCESSENTRY32>() };
            for (var ok = Process32First(snap, ref e); ok; ok = Process32Next(snap, ref e))
                if (e.th32ProcessID == pid) return (e.th32ParentProcessID, e.szExeFile);
            return null;
        }
        finally { CloseHandle(snap); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32
    {
        public int dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public int th32ModuleID, cntThreads, th32ParentProcessID, pcPriClassBase, dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, int reserved);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenSCManager(string? machine, string? db, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32.dll")] static extern bool QueryServiceStatusEx(IntPtr svc, int level, byte[] buf, int size, out int needed);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32First(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32Next(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, System.Text.StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
