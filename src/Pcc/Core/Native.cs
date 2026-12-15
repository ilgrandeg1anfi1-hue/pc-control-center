using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Pcc.Core;

/// Process launching across sessions (service → console session) and helpers' lifetime.
public static class Native
{
    public const uint NoSession = 0xFFFFFFFF;

    [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid, out uint session);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSQueryUserToken(uint session, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr tok, uint access, IntPtr attrs, int level, int type, out IntPtr newTok);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr tok, int cls, ref uint info, int len);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr tok, int cls, out IntPtr info, int len, out int retLen);
    [DllImport("userenv.dll", SetLastError = true)] static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
    [DllImport("userenv.dll", SetLastError = true)] static extern bool DestroyEnvironmentBlock(IntPtr env);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessAsUser(IntPtr tok, string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessAsUser(IntPtr tok, string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool LogonUser(string user, string domain, string? password, int type, int provider, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CreateRestrictedToken(IntPtr tok, uint flags, uint sidCount, IntPtr sids, uint privCount, IntPtr privs, uint restrictCount, IntPtr restrictSids, out IntPtr newTok);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr retSize);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);

    public static uint SessionOf(int pid) => ProcessIdToSessionId((uint)pid, out var s) ? s : NoSession;

    /// True when a user is logged on in that session (WTSQueryUserToken needs SYSTEM).
    public static bool HasUser(uint session)
    {
        if (!WTSQueryUserToken(session, out var t)) return false;
        CloseHandle(t);
        return true;
    }

    /// True when the user logged on in that session belongs to BUILTIN\Administrators (accounting for UAC split token).
    public static bool SessionIsAdmin(uint session)
    {
        if (!WTSQueryUserToken(session, out var tok)) return false;
        try
        {
            using (var id = new WindowsIdentity(tok))
                if (new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)) return true;
            // UAC filtered token: check the linked elevated token (TokenLinkedToken = 19)
            if (GetTokenInformation(tok, 19, out var linked, IntPtr.Size, out _) && linked != IntPtr.Zero)
            {
                try
                {
                    using var id = new WindowsIdentity(linked);
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
                finally { CloseHandle(linked); }
            }
            return false;
        }
        catch { return false; }
        finally { CloseHandle(tok); }
    }

    /// Starts a process as the logged-on user of the session (their normal, non-elevated token).
    public static Process StartAsUser(uint session, string cmdline)
    {
        if (!WTSQueryUserToken(session, out var tok)) throw new Win32Exception();
        try { return Start(tok, cmdline, withUserEnv: true); }
        finally { CloseHandle(tok); }
    }

    /// Starts a process as SYSTEM in the given session (needed to capture the lock screen and UAC desktop).
    public static Process StartAsSystem(uint session, string cmdline)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x02 | 0x08 | 0x01 | 0x100, out var tok)) throw new Win32Exception();
        try
        {
            if (!DuplicateTokenEx(tok, 0x02000000, IntPtr.Zero, 2, 1, out var dup)) throw new Win32Exception();
            try
            {
                if (!SetTokenInformation(dup, 12 /*TokenSessionId*/, ref session, 4)) throw new Win32Exception();
                return Start(dup, cmdline, withUserEnv: false);
            }
            finally { CloseHandle(dup); }
        }
        finally { CloseHandle(tok); }
    }

    static Process Start(IntPtr token, string cmdline, bool withUserEnv)
    {
        var env = IntPtr.Zero;
        if (withUserEnv && !CreateEnvironmentBlock(out env, token, false)) throw new Win32Exception();
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
            const uint flags = 0x08000000 /*CREATE_NO_WINDOW*/ | 0x00000400 /*CREATE_UNICODE_ENVIRONMENT*/;
            if (!CreateProcessAsUser(token, null, new StringBuilder(cmdline), IntPtr.Zero, IntPtr.Zero, false, flags, env, AppContext.BaseDirectory, ref si, out var pi))
                throw new Win32Exception();
            CloseHandle(pi.hThread);
            Process p;
            try { p = Process.GetProcessById(pi.dwProcessId); }
            finally { CloseHandle(pi.hProcess); }
            Job.Add(p);
            return p;
        }
        finally { if (env != IntPtr.Zero) DestroyEnvironmentBlock(env); }
    }

    /// Starts a network-facing process as LocalService (from SYSTEM; otherwise as the current user) and without privileges, with these three
    /// inheritable handles as its stdio and nothing else inherited. LocalService holds SeImpersonate, a known way from a compromised process to SYSTEM.
    /// It joins the caller's job, like any child: the helpers are in the service's kill-on-close job.
    public static Process StartUnprivileged(string cmdline, IntPtr stdin, IntPtr stdout, IntPtr stderr)
    {
        using var me = WindowsIdentity.GetCurrent(TokenAccessLevels.AllAccess);
        var service = IntPtr.Zero;
        if (me.IsSystem && !LogonUser("LocalService", "NT AUTHORITY", null, 5 /*LOGON32_LOGON_SERVICE*/, 0, out service)) throw new Win32Exception();
        IntPtr tok;
        try
        {
            if (!CreateRestrictedToken(me.IsSystem ? service : me.Token, 1 /*DISABLE_MAX_PRIVILEGE*/, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out tok)) throw new Win32Exception();
        }
        finally { if (service != IntPtr.Zero) CloseHandle(service); }
        var handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
        var size = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size); // fails by design: returns the size
        var list = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteIntPtr(handles, 0, stdin);
            Marshal.WriteIntPtr(handles, IntPtr.Size, stdout);
            Marshal.WriteIntPtr(handles, 2 * IntPtr.Size, stderr);
            if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) throw new Win32Exception();
            try
            {
                if (!UpdateProcThreadAttribute(list, 0, 0x20002 /*PROC_THREAD_ATTRIBUTE_HANDLE_LIST*/, handles, 3 * IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception();
                // lpDesktop "": a window station of its own logon session (LocalService has no access to the console's winsta0)
                var si = new STARTUPINFOEX
                {
                    StartupInfo = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFOEX>(), lpDesktop = "", dwFlags = 0x100 /*STARTF_USESTDHANDLES*/, hStdInput = stdin, hStdOutput = stdout, hStdError = stderr },
                    lpAttributeList = list,
                };
                const uint flags = 0x08000000 /*CREATE_NO_WINDOW*/ | 0x00080000 /*EXTENDED_STARTUPINFO_PRESENT*/;
                if (!CreateProcessAsUser(tok, null, new StringBuilder(cmdline), IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, AppContext.BaseDirectory, ref si, out var pi))
                    throw new Win32Exception();
                CloseHandle(pi.hThread);
                try { return Process.GetProcessById(pi.dwProcessId); }
                finally { CloseHandle(pi.hProcess); }
            }
            finally { DeleteProcThreadAttributeList(list); }
        }
        finally { Marshal.FreeHGlobal(list); Marshal.FreeHGlobal(handles); CloseHandle(tok); }
    }

    public static int PipeServerPid(System.IO.Pipes.NamedPipeClientStream pipe) =>
        GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid) ? (int)pid : -1;

    public static int PipeClientPid(System.IO.Pipes.NamedPipeServerStream pipe) =>
        GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid) ? (int)pid : -1;
}

/// Kill-on-close job: if the service dies, its helpers die with it.
static class Job
{
    static readonly Lazy<ProcessJob> Shared = new(() => new ProcessJob());
    public static void Add(Process p) => Shared.Value.Add(p);
}

/// Dedicated Win32 Job Object: groups a process and all its descendants (including grandchildren).
/// When killOnClose is true (default), disposing terminates the tree; when false, call Terminate() explicitly (e.g. on Stop)
/// so detached children survive normal completion.
public sealed class ProcessJob : IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref EXTENDED_LIMIT info, int len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct BASIC_LIMIT { public long a, b; public uint LimitFlags; public UIntPtr c, d; public uint e; public UIntPtr f; public uint g, h; }
    [StructLayout(LayoutKind.Sequential)] struct IO_COUNTERS { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)] struct EXTENDED_LIMIT { public BASIC_LIMIT Basic; public IO_COUNTERS Io; public UIntPtr a, b, c, d; }

    IntPtr _handle;

    public ProcessJob(bool killOnClose = true)
    {
        var h = CreateJobObject(IntPtr.Zero, null);
        if (h == IntPtr.Zero) return;
        if (!killOnClose) { _handle = h; return; }
        var info = new EXTENDED_LIMIT { Basic = new BASIC_LIMIT { LimitFlags = 0x2000 /*KILL_ON_JOB_CLOSE*/ } };
        if (SetInformationJobObject(h, 9 /*ExtendedLimitInformation*/, ref info, Marshal.SizeOf<EXTENDED_LIMIT>())) _handle = h;
        else CloseHandle(h);
    }

    public bool Add(Process p)
    {
        var h = Volatile.Read(ref _handle);
        if (h == IntPtr.Zero) return false;
        try { return AssignProcessToJobObject(h, p.Handle); }
        catch { return false; }
    }

    public void Terminate(uint exitCode = 1)
    {
        var h = Volatile.Read(ref _handle);
        if (h != IntPtr.Zero) TerminateJobObject(h, exitCode);
    }

    public void Dispose()
    {
        var h = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (h != IntPtr.Zero) CloseHandle(h);
    }
}
