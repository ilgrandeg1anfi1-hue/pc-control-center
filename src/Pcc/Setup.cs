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

    static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static int Run(Options o, string[] args)
    {
        if (!IsAdmin) { Console.Error.WriteLine("Serve un prompt dei comandi da amministratore."); return 5; }
        var dir = Options.ServiceDataDir;
        switch (o.Mode)
        {
            case "install": return Install(dir, o.Port);
            case "uninstall": return Uninstall(dir, args.Contains("--purge"));
            case "reset-password":
                SecureDir(dir);
                var db = new Db(Path.Combine(dir, "pcc.db"));
                db.Set("password", null);
                db.Exec("delete from sessions");
                new Totp(db).Disable(); // lost password usually means lost phone too: local reset clears the second factor
                Codes.Clear(dir);
                Console.WriteLine($"Password e verifica in due passaggi eliminate. Nuovo codice di configurazione: {Codes.Ensure(dir)}");
                return 0;
            case "setup-code":
                var f = Path.Combine(dir, "setup-code.txt");
                Console.WriteLine(File.Exists(f) ? File.ReadAllText(f) : "Nessun codice: la configurazione è già completata.");
                return 0;
        }
        return 2;
    }

    /// Data dir readable only by SYSTEM and Administrators (DB, setup code, logs).
    public static void SecureDir(string dir)
    {
        var di = Directory.CreateDirectory(dir);
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(acl);
    }

    static int Install(string dir, int port)
    {
        SecureDir(dir);
        // Ctrl+Alt+Del from the remote desktop needs SendSAS allowed for services (1) — remember the old value to restore it.
        using (var k = Registry.LocalMachine.CreateSubKey(PolicyKey))
        {
            var old = k.GetValue("SoftwareSASGeneration");
            var backup = Path.Combine(dir, "sas-policy-backup.txt");
            if (!File.Exists(backup)) File.WriteAllText(backup, old?.ToString() ?? "none");
            k.SetValue("SoftwareSASGeneration", 1, RegistryValueKind.DWord);
        }
        var exe = Environment.ProcessPath!;
        if (Sc("query", ServiceName) != 0)
        {
            var r = Sc("create", ServiceName, "binPath=", $"\"{exe}\" service --port {port}", "start=", "auto", "DisplayName=", "PC Control Center");
            if (r != 0) { Console.Error.WriteLine("Creazione del servizio non riuscita."); return r; }
        }
        Sc("description", ServiceName, "Accesso remoto e monitoraggio di questo PC tramite browser (solo rete Tailscale).");
        Sc("failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/30000");
        Sc("start", ServiceName);
        Console.WriteLine($"Servizio installato. Codice di configurazione: {(File.Exists(Path.Combine(dir, "setup-code.txt")) ? File.ReadAllText(Path.Combine(dir, "setup-code.txt")) : "(generato al primo avvio)")}");
        return 0;
    }

    static int Uninstall(string dir, bool purge)
    {
        Sc("stop", ServiceName);
        for (var i = 0; i < 20 && Process.GetProcessesByName("pcc").Any(p => p.Id != Environment.ProcessId && Native.SessionOf(p.Id) == 0); i++) Thread.Sleep(500);
        Sc("delete", ServiceName);
        var backup = Path.Combine(dir, "sas-policy-backup.txt");
        if (File.Exists(backup))
        {
            using var k = Registry.LocalMachine.CreateSubKey(PolicyKey);
            var old = File.ReadAllText(backup).Trim();
            if (old == "none") k.DeleteValue("SoftwareSASGeneration", false); else k.SetValue("SoftwareSASGeneration", int.Parse(old), RegistryValueKind.DWord);
            File.Delete(backup);
        }
        if (purge && Directory.Exists(dir)) Directory.Delete(dir, true);
        Console.WriteLine("Servizio rimosso.");
        return 0;
    }

    static int Sc(params string[] args)
    {
        var psi = new ProcessStartInfo("sc.exe") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }
}
