using System.Diagnostics;

namespace Pcc.Core;

/// Runs a console program and waits for it, with a timeout. Code -1 when it did not start or did not finish in time.
public static class Proc
{
    /// Windows' own tools by full path: the service runs as SYSTEM, and a bare name is also searched in the current directory and PATH.
    public static string SystemExe(string exe) => exe.ToLowerInvariant() switch
    {
        "powershell.exe" => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        "cmd.exe" or "powercfg.exe" or "reg.exe" or "shutdown.exe" or "sc.exe" or "netsh.exe" => Path.Combine(Environment.SystemDirectory, exe),
        _ => exe,
    };

    public static (int Code, string Output) Run(string exe, IEnumerable<string> args, int timeoutMs = 30_000, string timeoutMessage = "timed out")
    {
        try
        {
            var psi = new ProcessStartInfo(SystemExe(exe)) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                _ = o.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                _ = e.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                return (-1, timeoutMessage);
            }
            // Bound pipe drain in case a detached grandchild inherited stdout/stderr handles.
            var both = Task.WhenAll(o, e);
            if (!both.Wait(2000))
            {
                _ = o.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                _ = e.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            }
            var outText = o.IsCompletedSuccessfully ? o.Result : "";
            var errText = e.IsCompletedSuccessfully ? e.Result : "";
            return (p.ExitCode, outText + errText);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    /// What a program that has ended wrote, or "" when something it started (an app it put back up) still holds the pipe after 2 s.
    internal static async Task<string> Drain(Task<string> pipe)
    {
        if (await Task.WhenAny(pipe, Task.Delay(2000)) == pipe && pipe.IsCompletedSuccessfully) return pipe.Result;
        _ = pipe.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
        return "";
    }

    public static async Task<(int Code, string Output)> RunAsync(string exe, IEnumerable<string> args, int timeoutMs = 30_000, string timeoutMessage = "timed out", CancellationToken ct = default)
    {
        try
        {
            var psi = new ProcessStartInfo(SystemExe(exe)) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync(ct);
            var e = p.StandardError.ReadToEndAsync(ct);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            try
            {
                await p.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { p.Kill(true); } catch { }
                _ = o.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                _ = e.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
                return (-1, timeoutMessage);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                throw;
            }
            var (outText, errText) = (await Drain(o), await Drain(e));
            return (p.ExitCode, outText + errText);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
