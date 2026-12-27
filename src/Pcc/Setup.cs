using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc;

/// Admin commands: install / uninstall the service, local password reset, show the setup code.
public static class Setup
{
    public const string ServiceName = "PCControlCenter";
    const string PolicyKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    /// Service start type: true = with Windows, false = on demand, null = not installed (dev run).
    /// Updated through SCM (`sc config`) so Windows and Services.msc reflect the change immediately, not only after a reboot.
    public static bool? AutoStart
    {
        get
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{ServiceName}");
            return k?.GetValue("Start") is int v ? v == 2 : null;
        }
        set
        {
            if (value is not { } auto) return;
            if (Sc("config", ServiceName, "start=", auto ? "auto" : "demand") != 0)
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{ServiceName}", true);
                k?.SetValue("Start", auto ? 2 : 3, RegistryValueKind.DWord);
            }
        }
    }

    static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static int Run(Options o, string[] args)
    {
        if (!IsAdmin) { Console.Error.WriteLine("An administrator command prompt is required."); return 5; }
        var dir = Options.ServiceDataDir;
        switch (o.Mode)
        {
            case "install": return Install(dir, o.Port, args.Contains("--manual"));
            case "uninstall": return Uninstall(dir, o.Port, args.Contains("--purge"));
            case "reset-password":
                SecureDir(dir);
                var db = new Db(Path.Combine(dir, "pcc.db"));
                db.Set("password", null);
                db.Exec("delete from sessions");
                db.Exec("delete from passkeys");
                db.Exec("delete from share_keys");
                new Totp(db).Disable(); // lost password usually means lost phone too: local reset clears the second factor
                Codes.Clear(dir);
                Console.WriteLine($"Password and two-step verification deleted. New setup code: {Codes.Ensure(dir)}");
                return 0;
            case "setup-code":
                var f = Path.Combine(dir, "setup-code.txt");
                Console.WriteLine(File.Exists(f) ? File.ReadAllText(f) : "No code: setup is already complete.");
                return 0;
        }
        return 2;
    }

    /// Data dir readable only by SYSTEM and Administrators (DB, setup code, logs).
    public static void SecureDir(string dir)
    {
        // ProgramData lets any user create a folder and own it: one planted before the first install (or after a purge), with its own
        // database and password or a link elsewhere, would stay under that user's control. So would a file planted inside (a setup code,
        // a database) by an older version, which created the folder first and restricted it after. Set aside, never deleted: it may hold real data.
        if (new DirectoryInfo(dir) is { Exists: true } old && (Untrusted(old) || UntrustedContent(old)))
        {
            var aside = $"{dir}.untrusted-{DateTime.Now:yyyyMMdd-HHmmss}";
            Directory.Move(dir, aside);
            Console.Error.WriteLine($"{dir} was not created by an administrator: moved to {aside}");
        }
        var acl = Acl();
        var di = new DirectoryInfo(dir);
        di.Create(acl); // created with its ACL: there is no moment in which users may write in it
        // a user re-created it between the move and the creation: refuse to start rather than trust it
        if (Untrusted(di) || UntrustedContent(di)) throw new UnauthorizedAccessException($"{dir} was re-created by another user while it was being secured");
        di.SetAccessControl(acl); // an existing folder of ours gets the ACL back if it was changed
    }

    static DirectorySecurity Acl()
    {
        var acl = new DirectorySecurity();
        acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        acl.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return acl;
    }

    /// A link, or a file or folder owned by anyone but SYSTEM or Administrators (an owner can always rewrite its permissions).
    internal static bool Untrusted(FileSystemInfo fi)
    {
        if (fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
        try
        {
            FileSystemSecurity sec = fi is DirectoryInfo d ? d.GetAccessControl(AccessControlSections.Owner) : ((FileInfo)fi).GetAccessControl(AccessControlSections.Owner);
            var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner is null || !(owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
        }
        catch (UnauthorizedAccessException) { return true; } // permissions that hide the owner from SYSTEM and administrators were not set by us
    }

    /// Anything inside, at any depth, that is untrusted. Stops at the first one: a link is reported, never followed.
    internal static bool UntrustedContent(DirectoryInfo di)
    {
        try { return di.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }).Any(Untrusted); }
        catch (UnauthorizedAccessException) { return true; } // a subfolder we cannot even list
    }

    /// manual: the service does not start with Windows (then a remote power-on brings back the PC but not this site).
    static int Install(string dir, int port, bool manual = false)
    {
        var exe = Environment.ProcessPath!;
        // the service runs as SYSTEM: its exe must sit where only administrators can write (not a portable or downloaded copy)
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar;
        if (!exe.StartsWith(pf, StringComparison.OrdinalIgnoreCase))
        { Console.Error.WriteLine($"The service can only be installed from {pf} (use the setup). The portable version works without a service."); return 3; }
        // not PortFree: once the port is reserved nobody, this process included, can bind it to test
        if (!Running() && PortGuard.InUse(port))
        { Console.Error.WriteLine($"Port {port} is used by another program: close it and run the installation again."); return 4; }
        // reserved before the service first starts and for good: no other program can take the port at boot or while the service is stopped
        if (PortGuard.Reserve(port) is not 0 and var res) { Console.Error.WriteLine($"Port {port} could not be reserved (Windows error {res})."); return 4; }
        SecureDir(dir);
        // Ctrl+Alt+Del from the remote desktop needs SendSAS allowed for services (1) — remember the old value to restore it.
        using (var k = Registry.LocalMachine.CreateSubKey(PolicyKey))
        {
            var old = k.GetValue("SoftwareSASGeneration");
            var backup = Path.Combine(dir, "sas-policy-backup.txt");
            if (!File.Exists(backup)) File.WriteAllText(backup, old?.ToString() ?? "none");
            k.SetValue("SoftwareSASGeneration", 1, RegistryValueKind.DWord);
        }
        if (Sc("query", ServiceName) != 0)
        {
            var r = Sc("create", ServiceName, "binPath=", $"\"{exe}\" service --port {port}", "start=", "auto", "DisplayName=", "PC Control Center");
            if (r != 0) { Console.Error.WriteLine("Failed to create the service."); return r; }
        }
        var cfgRes = Sc("config", ServiceName, "binPath=", $"\"{exe}\" service --port {port}", "start=", manual ? "demand" : "auto", "depend=", "Tcpip/EventLog"); // also on reinstall: path, port, deps and start mode stay in sync
        if (cfgRes != 0) { Console.Error.WriteLine($"Failed to configure the service (sc config: {cfgRes})."); return cfgRes; }
        Sc("description", ServiceName, "Remote access and monitoring of this PC through a browser (Tailscale network only).");
        Sc("failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/30000");
        Sc("failureflag", ServiceName, "1"); // trigger recovery restarts on non-crash failures too (e.g. startup error exit)
        // the WebRTC link (pcc-link.exe, UDP) answers only devices of the Tailscale network, on this PC's Tailscale address
        Proc.Run("netsh.exe", ["advfirewall", "firewall", "delete", "rule", $"name={LinkRule}"]);
        if (Proc.Run("netsh.exe", ["advfirewall", "firewall", "add", "rule", $"name={LinkRule}", "dir=in", "action=allow", "protocol=UDP", "profile=any", "edge=no",
            $"program={Path.Combine(Path.GetDirectoryName(exe)!, "pcc-link.exe")}", $"localip={Tailnet}", $"remoteip={Tailnet}"]).Code != 0)
            Console.Error.WriteLine("Firewall rule for the direct connection was not created: remote desktop will use only the standard connection.");
        // the phone as a Windows camera: the DLL that the camera service loads
        var camera = Path.Combine(Path.GetDirectoryName(exe)!, Devices.VirtualCamera.Dll);
        if (File.Exists(camera))
            using (var k = Registry.LocalMachine.CreateSubKey(Devices.VirtualCamera.ClsidKey + @"\InprocServer32"))
            {
                k.SetValue(null, camera);
                k.SetValue("ThreadingModel", "Both");
            }
        // 1056 = already running (reinstall over a running service)
        if (Sc("start", ServiceName) is not (0 or 1056) and var e) { Console.Error.WriteLine($"The service is installed but does not start (sc start: {e})."); return e; }
        Console.WriteLine($"Service installed. Setup code: {(File.Exists(Path.Combine(dir, "setup-code.txt")) ? File.ReadAllText(Path.Combine(dir, "setup-code.txt")) : "(generated on first start)")}");
        return 0;
    }

    static bool Running()
    {
        try { using var sc = new System.ServiceProcess.ServiceController(ServiceName); return sc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped; }
        catch (InvalidOperationException) { return false; } // not installed
    }

    static int Uninstall(string dir, int port, bool purge)
    {
        Sc("stop", ServiceName);
        for (var i = 0; i < 20; i++)
        {
            var procs = Process.GetProcessesByName("pcc");
            var alive = false;
            try { alive = procs.Any(p => p.Id != Environment.ProcessId && Native.SessionOf(p.Id) == 0); }
            finally { foreach (var p in procs) p.Dispose(); }
            if (!alive) break;
            Thread.Sleep(500);
        }
        Sc("delete", ServiceName);
        Proc.Run("netsh.exe", ["advfirewall", "firewall", "delete", "rule", $"name={LinkRule}"]);
        PortGuard.Release(port);
        Registry.LocalMachine.DeleteSubKeyTree(Devices.VirtualCamera.ClsidKey, false);
        var backup = Path.Combine(dir, "sas-policy-backup.txt");
        if (File.Exists(backup))
        {
            using var k = Registry.LocalMachine.CreateSubKey(PolicyKey);
            var old = File.ReadAllText(backup).Trim();
            if (old == "none") k.DeleteValue("SoftwareSASGeneration", false);
            else if (int.TryParse(old, out var sasVal)) k.SetValue("SoftwareSASGeneration", sasVal, RegistryValueKind.DWord);
            File.Delete(backup);
        }
        if (purge && Directory.Exists(dir)) Directory.Delete(dir, true);
        Console.WriteLine("Service removed.");
        return 0;
    }

    const string LinkRule = "PC Control Center Link", Tailnet = "100.64.0.0/10,fd7a:115c:a1e0::/48";

    static int Sc(params string[] args)
    {
        var psi = new ProcessStartInfo(Proc.SystemExe("sc.exe")) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }
}
