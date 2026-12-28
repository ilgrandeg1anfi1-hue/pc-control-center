using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Pcc.Core;

namespace Pcc.Jobs;

/// Runs long tasks (scans, cleanups, custom actions) with streamed output and stop. One per process:
/// the service runs system jobs, the user helper runs the user's. Output goes to clients as "job" messages and to the jobs table.
public sealed class Runner : IDisposable
{
    public sealed class Job
    {
        public long Id { get; init; }
        public required string Scope { get; init; }
        public required string Kind { get; init; }
        public required string Title { get; init; }
        public long Started { get; init; }
        public string Status { get; set; } = "running";
        public int? ExitCode { get; set; }
        internal readonly StringBuilder Output = new();
        internal readonly StringBuilder Pending = new();
        internal readonly CancellationTokenSource Cts = new();
        internal Process? Process;

        /// Appends output; flushed to clients a few times a second.
        public void Log(string text) { lock (Output) { Output.Append(text); Pending.Append(text); if (Output.Length > MaxOutput * 2) Output.Remove(0, Output.Length - MaxOutput); } }
        public void Line(string text) => Log(text + "\n");
        internal string Text { get { lock (Output) return Last(Output.Length); } }
        /// Without what the next push brings: a page that opens the job now would show it twice.
        internal string Sent { get { lock (Output) return Last(Math.Max(0, Output.Length - Pending.Length)); } }
        string Last(int end) => Output.ToString(Math.Max(0, end - MaxOutput), Math.Min(end, MaxOutput));
    }

    const int MaxOutput = 64 * 1024;
    readonly ConcurrentDictionary<long, Job> _running = new();
    readonly Db _db;
    readonly Hub _hub;
    readonly string _scope;
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _wake = new(0, 1);

    public Runner(Db db, Hub hub, Options o)
    {
        _db = db; _hub = hub;
        _scope = o.Mode == "service" ? "system" : "user";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        db.Exec("update jobs set status='interrupted' where status='running'");
        _ = Flush(_stop.Token);
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var j in _running.Values) try { j.Cts.Cancel(); } catch (ObjectDisposedException) { }
        _stop.Dispose();
        _wake.Dispose();
    }

    void SignalFlush() { try { _wake.Release(); } catch (Exception e) when (e is SemaphoreFullException or ObjectDisposedException) { } }

    public int RunningCount => _running.Count;

    public Job Start(string kind, string title, Func<Job, CancellationToken, Task<int>> work)
    {
        var started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var id = (long)_db.Scalar("insert into jobs(ts,kind,title,status) values($t,$k,$n,'running') returning id", ("$t", started), ("$k", kind), ("$n", title))!;
        _db.Exec("delete from jobs where id <= $id - 200 and status <> 'running'", ("$id", id)); // keep the last 200 (each holds up to 64 KB of output)
        var job = new Job { Id = id, Scope = _scope, Kind = kind, Title = title, Started = started };
        _running[id] = job;
        Push(job, "");
        SignalFlush();
        _ = Task.Run(async () =>
        {
            // not an action, which can be a program left open all day, nor a routine: its steps have their own (the pause too)
            using var awake = kind is "action" or "routine" ? null : new KeepAwake(title);
            try { job.ExitCode = await work(job, job.Cts.Token); job.Status = job.Cts.IsCancellationRequested ? "stopped" : job.ExitCode == 0 ? "done" : "failed"; }
            catch (OperationCanceledException) { job.Status = "stopped"; }
            catch (Exception e) { job.Line("Error: " + e.Message); job.Status = "failed"; }
            if (job.Status == "stopped") job.Line("\n— Stopped");
            // the job is over either way: a DB hiccup must not leave it "running" in memory (the row is fixed at the next start)
            try { _db.Exec("update jobs set status=$s, exit_code=$c, output=$o where id=$id", ("$s", job.Status), ("$c", job.ExitCode), ("$o", job.Text), ("$id", id)); }
            finally { _running.TryRemove(id, out _); Push(job, Take(job)); job.Cts.Dispose(); }
        });
        return job;
    }

    /// A process job: stdout and stderr are streamed; stop kills the whole process tree (including grandchildren via Job Object).
    public Job StartProcess(string kind, string title, ProcessStartInfo psi) => Start(kind, title, async (job, ct) =>
    {
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = psi.RedirectStandardError = true;
        psi.StandardOutputEncoding ??= Encoding.GetEncoding((int)GetOEMCP()); // console programs write in the OEM code page
        psi.StandardErrorEncoding ??= psi.StandardOutputEncoding;
        job.Line("> " + psi.FileName + (psi.ArgumentList.Count > 0 ? " " + string.Join(' ', psi.ArgumentList) : psi.Arguments.Length > 0 ? " " + psi.Arguments : ""));
        // killOnClose: false so detached children started by a script survive normal completion; Stop terminates the entire Job Object.
        using var pjob = new ProcessJob(killOnClose: false);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start");
        pjob.Add(p);
        job.Process = p;
        using var reg = ct.Register(() => { pjob.Terminate(); try { p.Kill(entireProcessTree: true); } catch { } });
        using var pumpCts = new CancellationTokenSource();
        var pumps = Task.WhenAll(Pump(p.StandardOutput, job, pumpCts.Token), Pump(p.StandardError, job, pumpCts.Token));
        await p.WaitForExitAsync(CancellationToken.None);
        // a child left running (e.g. a server started by a script) keeps the pipes open: the job ends with the main process
        if (await Task.WhenAny(pumps, Task.Delay(2000)) != pumps)
        {
            pumpCts.Cancel();
            job.Line("\n(a process started by the job is still running; its output is no longer shown)");
        }
        return p.ExitCode;
    });

    static async Task Pump(StreamReader r, Job job, CancellationToken ct)
    {
        var buf = new char[4096];
        try
        {
            int n;
            while ((n = await r.ReadAsync(buf.AsMemory(), ct)) > 0) job.Log(new string(buf, 0, n).Replace("\r\n", "\n"));
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException) { }
    }

    public bool Stop(long id)
    {
        if (!_running.TryGetValue(id, out var job)) return false;
        try { job.Cts.Cancel(); } catch (ObjectDisposedException) { return false; }
        return true;
    }

    public object List() => _db.Query("select id,ts,kind,title,status,exit_code from jobs order by id desc limit 50", r => new
    {
        id = r.GetInt64(0), scope = _scope, started = r.GetInt64(1), kind = r.GetString(2), title = r.GetString(3),
        status = _running.ContainsKey(r.GetInt64(0)) ? "running" : r.GetString(4), exitCode = r.IsDBNull(5) ? (int?)null : r.GetInt32(5),
    });

    public object? Get(long id)
    {
        if (_running.TryGetValue(id, out var j)) return new { id, scope = _scope, started = j.Started, kind = j.Kind, title = j.Title, status = j.Status, exitCode = j.ExitCode, output = j.Status == "running" ? j.Sent : j.Text };
        return _db.Query("select ts,kind,title,status,exit_code,output from jobs where id=$id", r => new
        {
            id, scope = _scope, started = r.GetInt64(0), kind = r.GetString(1), title = r.GetString(2), status = r.GetString(3),
            exitCode = r.IsDBNull(4) ? (int?)null : r.GetInt32(4), output = r.GetString(5),
        }, ("$id", id)).FirstOrDefault();
    }

    /// What was typed and printed in a terminal or with an agent: as private as they were while open.
    // custom-action output can hold anything a command printed; SECURITY.md keeps it behind the password, so a read-scope agent token cannot read it
    public bool IsTranscript(long id) => _db.Query("select 1 from jobs where id=$id and kind in ('terminal','agent','action')", r => r.GetInt64(0), ("$id", id)).Any();

    public void Clear() => _db.Exec("delete from jobs where status <> 'running'");

    static string Take(Job j) { lock (j.Output) { var s = j.Pending.ToString(); j.Pending.Clear(); return s; } }

    void Push(Job j, string append) => _hub.Broadcast("job", new { id = j.Id, scope = j.Scope, kind = j.Kind, title = j.Title, started = j.Started, status = j.Status, exitCode = j.ExitCode, append });

    async Task Flush(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Sleep with zero timer wakeups when no jobs are active (idle or paused).
                if (_running.IsEmpty) await _wake.WaitAsync(ct);
                while (!_running.IsEmpty && !ct.IsCancellationRequested)
                {
                    await Task.Delay(250, ct);
                    foreach (var j in _running.Values)
                        if (Take(j) is { Length: > 0 } s) Push(j, s);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    [DllImport("kernel32.dll")] static extern uint GetOEMCP();
}
