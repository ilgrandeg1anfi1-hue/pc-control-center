using System.Diagnostics;

namespace Pcc.Core;

/// Runs a console program and waits for it, with a timeout. Code -1 when it did not start or did not finish in time.
public static class Proc
{
    /// Windows' own tools by full path: the service runs as SYSTEM, and a bare name is also searched in the current directory and PATH.
    public static string SystemExe(string exe) => exe.ToLowerInvariant() switch
    {
        "powershell.exe" => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        "powercfg.exe" or "reg.exe" or "shutdown.exe" or "sc.exe" or "netsh.exe" => Path.Combine(Environment.SystemDirectory, exe),
        _ => exe,
    };

    public static (int Code, string Output) Run(string exe, IEnumerable<string> args, int timeoutMs = 30_000, string timeoutMessage = "tempo scaduto")
    {
        try
        {
            var psi = new ProcessStartInfo(SystemExe(exe)) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-1, timeoutMessage); }
            return (p.ExitCode, o.Result + e.Result);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
