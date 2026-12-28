using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Pcc;
using Pcc.Agents;
using Pcc.Apps;
using Pcc.Core;
using Pcc.Devices;
using Pcc.Files;
using Pcc.Jobs;
using Pcc.Monitoring;
using Pcc.Remote;
using Vortice.DXGI;
using Vortice.MediaFoundation;

[Collection("VirtualCamera")]
public class StabilityTests
{
    [Fact]
    public void Sampler_retries_wmi_until_populated()
    {
        var now = 100L * Stopwatch.Frequency;
        var diskCalls = 0;
        var gpuCalls = 0;
        var sampler = new Sampler(
            diskModels: () => ++diskCalls == 1 ? [] : new Dictionary<int, string> { [0] = "Samsung 990 Pro" },
            adapters: () => ++gpuCalls == 1 ? [] : [("NVIDIA GeForce RTX", 8L << 30)],
            clockTicks: () => now);

        // First read at early boot: WMI unavailable -> empty
        Assert.Empty(sampler.EnsureDiskModels());
        Assert.Empty(sampler.EnsureAdapters());
        Assert.Equal(1, diskCalls);
        Assert.Equal(1, gpuCalls);

        // Within 30 s cooldown: does not hammer WMI
        now += 10L * Stopwatch.Frequency;
        Assert.Empty(sampler.EnsureDiskModels());
        Assert.Equal(1, diskCalls);

        // After 30 s: retries and recovers automatically
        now += 25L * Stopwatch.Frequency;
        Assert.Equal("Samsung 990 Pro", sampler.EnsureDiskModels()[0]);
        Assert.Equal("NVIDIA GeForce RTX", sampler.EnsureAdapters()[0].Name);
        Assert.Equal(2, diskCalls);
        Assert.Equal(2, gpuCalls);

        // Once populated: cached permanently without further WMI calls
        now += 60L * Stopwatch.Frequency;
        Assert.Single(sampler.EnsureDiskModels());
        Assert.Single(sampler.EnsureAdapters());
        Assert.Equal(2, diskCalls);
        Assert.Equal(2, gpuCalls);

        // Windows counts others (a drive plugged in, a driver restarted): read again, once
        for (var i = 0; i < 2; i++) { now += 60L * Stopwatch.Frequency; sampler.EnsureDiskModels([0, 1]); sampler.EnsureAdapters(["luid_0x0_0x2"]); }
        Assert.Equal(3, diskCalls);
        Assert.Equal(3, gpuCalls);
    }

    [Fact]
    public void Gpu_load_is_not_the_last_one_seen_while_it_is_not_measured()
    {
        var sampler = new Sampler();
        sampler.Gpus();
        Assert.All(sampler.Gpus(skipEnginePoll: true), g => Assert.Null(g.Load));
    }

    [Fact]
    public async Task A_program_without_windows_is_ended_at_once()
    {
        using var p = Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        var t = Stopwatch.StartNew();
        Assert.Equal(1, await HeavyApps.End([p], tree: false));
        Assert.True(p.WaitForExit(2000));
        Assert.True(t.ElapsedMilliseconds < 5000, "nobody to ask: no wait");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnableWindow(IntPtr h, bool on);

    [Fact]
    public async Task A_program_with_two_windows_is_asked_to_close_both()
    {
        const string Forms = "Add-Type -AssemblyName System.Windows.Forms; $two = 1..2 | % { $f = New-Object Windows.Forms.Form; $f.Text = 'x'; $f.StartPosition = 'Manual'; $f.Left = -9000; $f.Top = -9000; $f.Show(); $f }; while ($two.Visible -contains $true) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 30 }";
        using var p = Process.Start(new ProcessStartInfo("powershell", ["-NoProfile", "-Command", Forms]) { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            for (var i = 0; i < 150 && OpenWindows.List().Count(w => w.Pid == p.Id) < 2; i++) await Task.Delay(100);
            Assert.Equal(1, await HeavyApps.End([p], tree: false, force: false, wait: 5000));
            Assert.Equal(0, p.ExitCode); // by itself
        }
        finally { if (!p.HasExited) p.Kill(); }
    }

    /// A window that is still there after it was asked to close may be asking to save. Out of sight, beside the screens.
    [Fact]
    public async Task A_program_that_asks_to_save_is_left_open_unless_forced()
    {
        const string Form = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.StartPosition = 'Manual'; $f.Left = -9000; $f.Top = -9000; $f.Add_FormClosing({ $_.Cancel = $true }); [void]$f.ShowDialog()";
        using var p = Process.Start(new ProcessStartInfo("powershell", ["-NoProfile", "-Command", Form]) { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            for (var i = 0; i < 150 && p.MainWindowHandle == 0; i++) { await Task.Delay(100); p.Refresh(); }
            Assert.NotEqual(0, p.MainWindowHandle);
            Assert.Equal(0, await HeavyApps.End([p], tree: false, force: false, wait: 1000));
            Assert.False(p.HasExited);
            EnableWindow(p.MainWindowHandle, false); // as while a question of its own is in front of it: Windows does not ask it again
            Assert.Equal(0, await HeavyApps.End([p], tree: false, force: false, wait: 1000));
            Assert.False(p.HasExited);
            Assert.Equal(1, await HeavyApps.End([p], tree: false, wait: 1000));
            Assert.True(p.WaitForExit(2000));
        }
        finally { if (!p.HasExited) p.Kill(); }
    }

    [Fact]
    public void Helpers_suppresses_false_alerts_on_logoff_and_session_exit()
    {
        Assert.True(Helpers.ShouldAlertExit(wanted: true, oldSession: 1, activeSession: 1, exitCode: 1));
        Assert.False(Helpers.ShouldAlertExit(wanted: false, oldSession: 1, activeSession: 1, exitCode: 1));
        Assert.False(Helpers.ShouldAlertExit(wanted: true, oldSession: 1, activeSession: 2, exitCode: 1));
        Assert.False(Helpers.ShouldAlertExit(wanted: true, oldSession: 1, activeSession: 1, exitCode: unchecked((int)0x40010004)));
        Assert.False(Helpers.ShouldAlertExit(wanted: true, oldSession: 1, activeSession: 1, exitCode: unchecked((int)0xC000013A)));
    }

    [Fact]
    public void Helpers_desktop_on_demand_respects_idle_timeout_and_active_viewers()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var timeout = TimeSpan.FromMinutes(2);
        Assert.False(Helpers.ShouldKeepDesktopAlive(hasSession: false, lastUsedTicks: now.Ticks, utcNow: now, inUse: true, idleTimeout: timeout));
        Assert.False(Helpers.ShouldKeepDesktopAlive(hasSession: true, lastUsedTicks: 0, utcNow: now, inUse: false, idleTimeout: timeout));
        Assert.True(Helpers.ShouldKeepDesktopAlive(hasSession: true, lastUsedTicks: now.AddMinutes(-1).Ticks, utcNow: now, inUse: false, idleTimeout: timeout));
        Assert.False(Helpers.ShouldKeepDesktopAlive(hasSession: true, lastUsedTicks: now.AddMinutes(-3).Ticks, utcNow: now, inUse: false, idleTimeout: timeout));
        Assert.True(Helpers.ShouldKeepDesktopAlive(hasSession: true, lastUsedTicks: now.AddMinutes(-10).Ticks, utcNow: now, inUse: true, idleTimeout: timeout));
    }

    [Fact]
    public void Monitor_scales_poll_delay_when_idle()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), Pcc.Monitoring.Monitor.PollDelay(hasClients: true, paused: false));
        Assert.Equal(TimeSpan.FromSeconds(5), Pcc.Monitoring.Monitor.PollDelay(hasClients: false, paused: false));
        Assert.Equal(TimeSpan.FromSeconds(1), Pcc.Monitoring.Monitor.PollDelay(hasClients: false, paused: true));
    }

    [Fact]
    public void ServiceLog_writes_to_file_without_throwing()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            ServiceLog.WriteFatal(dir.FullName, new InvalidOperationException("boom"));
            var text = File.ReadAllText(ServiceLog.LogPath(dir.FullName));
            Assert.Contains("[CRIT] Service: fatal service error", text);
            Assert.Contains("InvalidOperationException: boom", text);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void HwInfo_parse_ignores_non_finite_values_and_survives_torn_headers()
    {
        var now = DateTimeOffset.UtcNow;
        // Build a valid buffer with 1 sensor and 3 readings (valid, NaN, +Inf, negative/OOB sensor idx)
        const int sSize = 264, rSize = 316, sOff = 44;
        var rOff = sOff + sSize;
        var buf = new byte[rOff + 3 * rSize];
        void U32(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(o), v);
        void Str(int o, string s) => Encoding.Latin1.GetBytes(s).CopyTo(buf, o);
        U32(0, 0x53695748);
        BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(12), now.ToUnixTimeSeconds());
        U32(20, sOff); U32(24, sSize); U32(28, 1);
        U32(32, (uint)rOff); U32(36, rSize); U32(40, 3);
        Str(sOff + 8, "CPU [#0]");
        // Reading 0: NaN -> must be skipped
        U32(rOff, 1); U32(rOff + 4, 0); Str(rOff + 12, "BadNaN");
        BinaryPrimitives.WriteDoubleLittleEndian(buf.AsSpan(rOff + 12 + 256 + 16), double.NaN);
        // Reading 1: +Infinity -> must be skipped
        var r1 = rOff + rSize;
        U32(r1, 1); U32(r1 + 4, 0); Str(r1 + 12, "BadInf");
        BinaryPrimitives.WriteDoubleLittleEndian(buf.AsSpan(r1 + 12 + 256 + 16), double.PositiveInfinity);
        // Reading 2: valid value with huge sensor idx (0x80000001 -> negative if cast to int) -> group "?"
        var r2 = rOff + 2 * rSize;
        U32(r2, 1); U32(r2 + 4, 0x80000001u); Str(r2 + 12, "GoodTemp");
        BinaryPrimitives.WriteDoubleLittleEndian(buf.AsSpan(r2 + 12 + 256 + 16), 42.5);

        var (state, list) = HwInfo.Parse(buf, now);
        Assert.Equal("ok", state);
        var single = Assert.Single(list);
        Assert.Equal("?", single.Group);
        Assert.Equal("GoodTemp", single.Label);
        Assert.Equal(42.5, single.Value);

        // Torn header with out-of-range unix timestamp must return "expired", not throw
        var badTime = (byte[])buf.Clone();
        BinaryPrimitives.WriteInt64LittleEndian(badTime.AsSpan(12), long.MaxValue);
        Assert.Equal("expired", HwInfo.Parse(badTime, now).State);

        // Torn header with huge counts must return "expired", not OOM
        var hugeCount = (byte[])buf.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(hugeCount.AsSpan(28), 0xFFFF_FFFFu);
        Assert.Equal("expired", HwInfo.Parse(hugeCount, now).State);
    }

    [Fact]
    public async Task Mode_WaitActive_handles_far_future_until_without_timer_overflow()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var mode = new Mode(() => now);
        // 100 days ahead (exceeds .NET Timer's ~49.7-day uint.MaxValue ms limit)
        mode.Mirror(true, now.AddDays(100).ToUnixTimeMilliseconds());
        using var cts = new CancellationTokenSource(2000);
        var waitTask = mode.WaitActive(cts.Token);
        await Task.Delay(50);
        Assert.False(waitTask.IsCompleted);
        mode.Resume();
        Assert.True(await waitTask);
    }

    [Fact]
    public void FilesApi_MoveDir_supports_case_only_rename_on_ntfs()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var lower = Path.Combine(dir.FullName, "myfolder");
            var mixed = Path.Combine(dir.FullName, "MyFolder");
            Directory.CreateDirectory(lower);
            FilesApi.MoveDir(lower, mixed);
            var actual = Directory.GetDirectories(dir.FullName).Single();
            Assert.Equal("MyFolder", Path.GetFileName(actual));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void RateControl_ignores_non_finite_and_negative_rtt()
    {
        var rc = new RateControl(5000);
        rc.Sample(30, 0);
        rc.Sample(double.NaN, 600);
        rc.Sample(double.PositiveInfinity, 1200);
        rc.Sample(-50, 1800);
        Assert.True(double.IsFinite(rc.Rtt));
        Assert.True(rc.Rtt >= 0);
    }

    [Fact]
    public void Cursor_ToRgba_returns_null_on_truncated_buffer_or_invalid_pitch()
    {
        var tiny = new byte[4];
        Assert.Null(Pcc.Remote.Cursor.ToRgba(tiny, new OutduplPointerShapeInfo { Type = 1, Width = 32, Height = 64, Pitch = 4 }));
        Assert.Null(Pcc.Remote.Cursor.ToRgba(tiny, new OutduplPointerShapeInfo { Type = 2, Width = 32, Height = 32, Pitch = 128 }));
        Assert.Null(Pcc.Remote.Cursor.ToRgba(new byte[1024], new OutduplPointerShapeInfo { Type = 2, Width = 8, Height = 8, Pitch = 0 }));
    }

    [Fact]
    public void Corrupt_db_json_does_not_crash_readers()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "corrupt.db"));
            db.Set("custom_agents", "{broken");
            db.Set("agent_history", "{broken");
            db.Set("thresholds", "{broken");
            Assert.Empty(Terminals.Custom(db));
            using var claude = new Claude(db, new Hub(), new Events(db, new Hub()), Microsoft.Extensions.Logging.Abstractions.NullLogger<Claude>.Instance);
            Assert.Empty(claude.Recent());
            using var mon = new Pcc.Monitoring.Monitor(db, new Hub(), new Events(db, new Hub()), new Mode(), Microsoft.Extensions.Logging.Abstractions.NullLogger<Pcc.Monitoring.Monitor>.Instance);
            Assert.Equal(90, mon.Limits.CpuTemp);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    [Fact]
    public void Runner_starts_many_jobs_at_once()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "many.db"));
            using var runner = new Runner(db, new Hub(), new Options("run", dir.FullName, 47100, dir.FullName));
            for (var round = 0; round < 3; round++)
                Parallel.For(0, 16, _ => runner.Start("t", "t", (_, _) => Task.FromResult(0)));
            Assert.True(SpinWait.SpinUntil(() => runner.RunningCount == 0, 10_000));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    [Fact]
    public void A_job_opened_while_it_writes_leaves_out_what_the_next_push_brings()
    {
        var job = new Runner.Job { Id = 1, Scope = "user", Kind = "t", Title = "t" };
        job.Line("one");
        job.Pending.Clear(); // pushed
        job.Line("two");
        Assert.Equal("one\n", job.Sent);
        Assert.Equal("one\ntwo\n", job.Text);
        job.Log(new string('x', 200_000)); // more than is kept: nothing of it was pushed
        Assert.Equal("", job.Sent);
        Assert.Equal(64 * 1024, job.Text.Length);
    }

    [Fact]
    public async Task Runner_StartProcess_preserves_detached_child_on_normal_exit()
    {
        var dir = Directory.CreateTempSubdirectory();
        int? childPid = null;
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "r.db"));
            using var runner = new Runner(db, new Hub(), new Options("run", dir.FullName, 47100, dir.FullName));
            var psi = new ProcessStartInfo(Proc.SystemExe("powershell.exe"))
            {
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "$p = Start-Process -FilePath (Get-Command powershell.exe).Source -ArgumentList '-NoProfile','-Command','Start-Sleep 30' -WindowStyle Hidden -PassThru; Write-Output $p.Id" },
            };
            var job = runner.StartProcess("action", "spawn-child", psi);
            Assert.True(SpinWait.SpinUntil(() => runner.RunningCount == 0, 15_000), "job did not finish");
            Assert.Equal("done", job.Status);
            var pidLine = job.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(l => int.TryParse(l, out _));
            Assert.NotNull(pidLine);
            childPid = int.Parse(pidLine!);
            await Task.Delay(200);
            using var child = Process.GetProcessById(childPid.Value);
            Assert.False(child.HasExited, "detached child was killed on normal job completion");
        }
        finally
        {
            if (childPid is { } pid) try { using var p = Process.GetProcessById(pid); if (!p.HasExited) p.Kill(true); } catch { }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task Runner_StartProcess_stop_terminates_descendants_via_job_object()
    {
        var dir = Directory.CreateTempSubdirectory();
        int? grandchildPid = null;
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "r2.db"));
            using var runner = new Runner(db, new Hub(), new Options("run", dir.FullName, 47100, dir.FullName));
            // Spawns a detached sleeper process, prints its PID, then waits so Stop must terminate both parent and child via Job Object.
            var psi = new ProcessStartInfo(Proc.SystemExe("powershell.exe"))
            {
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "$p = Start-Process -FilePath (Get-Command powershell.exe).Source -ArgumentList '-NoProfile','-Command','Start-Sleep 60' -WindowStyle Hidden -PassThru; Write-Output ('PID:' + $p.Id); Start-Sleep 60" },
            };
            var job = runner.StartProcess("action", "stop-tree", psi);
            int? ReadPid()
            {
                var hit = job.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault(l => l.StartsWith("PID:") && int.TryParse(l[4..], out _));
                return hit is not null ? int.Parse(hit[4..]) : null;
            }
            Assert.True(SpinWait.SpinUntil(() => (grandchildPid = ReadPid()) is not null, 15_000), "child PID was not printed");
            var targetPid = grandchildPid!.Value;
            Assert.True(runner.Stop(job.Id));
            Assert.True(SpinWait.SpinUntil(() => runner.RunningCount == 0, 10_000), "job did not stop");
            Assert.Equal("stopped", job.Status);
            var gone = SpinWait.SpinUntil(() =>
            {
                try { using var p = Process.GetProcessById(targetPid); return p.HasExited; }
                catch (ArgumentException) { return true; }
            }, 5_000);
            Assert.True(gone, "descendant process survived runner.Stop");
            await Task.CompletedTask;
        }
        finally
        {
            if (grandchildPid is { } pid) try { using var p = Process.GetProcessById(pid); if (!p.HasExited) p.Kill(true); } catch { }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint reserved, uint apartment);

    [Fact]
    public async Task Webcam_CaptureFrames_streams_jpegs_and_cancels_cleanly_without_leaks()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "cam", VirtualCamera.Dll))) dir = Path.GetDirectoryName(dir.TrimEnd('\\'));
        if (dir is null) return;

        _ = CoInitializeEx(0, 0);
        MediaFactory.MFStartup(false).CheckError();
        var (factory, raw, canUnload) = ActivateVirtualCamera(Path.Combine(dir, "src", "cam", VirtualCamera.Dll));
        try
        {
            using (var act = new IMFActivate(raw))
            {
                for (var round = 0; round < 2; round++)
                {
                    using var cts = new CancellationTokenSource();
                    var frames = new List<byte[]>();
                    var cancelInCallback = round == 0;
                    var capture = Webcam.CaptureFrames(act, (frame, _) =>
                    {
                        frames.Add(frame);
                        if (cancelInCallback && frames.Count >= 2) cts.Cancel();
                        return Task.CompletedTask;
                    }, cts.Token);
                    if (!cancelInCallback) cts.CancelAfter(300); // cancel asynchronously while ReadSample is in flight

                    var done = await Task.WhenAny(capture, Task.Delay(5000));
                    Assert.True(done == capture, $"round {round}: CaptureFrames did not finish promptly after cancel");
                    await capture; // surface any unexpected exception
                    Assert.True(frames.Count >= 2, $"round {round}: expected >=2 frames, got {frames.Count}");
                    Assert.All(frames, f =>
                    {
                        Assert.True(f.Length > 1000, "JPEG frame unexpectedly small");
                        Assert.Equal(0xFF, f[0]);
                        Assert.Equal(0xD8, f[1]);
                        Assert.Equal(0xFF, f[^2]);
                        Assert.Equal(0xD9, f[^1]);
                    });
                }
            }
        }
        finally
        {
            Marshal.Release(factory);
        }
        Assert.True(SpinWait.SpinUntil(() => canUnload() == 0, 2000), "zero leaked COM references to the camera DLL");
    }

    static unsafe (nint Factory, nint Activate, Func<int> CanUnload) ActivateVirtualCamera(string dllPath)
    {
        var dll = NativeLibrary.Load(dllPath);
        var get = (delegate* unmanaged<Guid*, Guid*, nint*, int>)NativeLibrary.GetExport(dll, "DllGetClassObject");
        var canUnloadPtr = (delegate* unmanaged<int>)NativeLibrary.GetExport(dll, "DllCanUnloadNow");
        Guid clsid = new(VirtualCamera.Clsid), factoryId = new("00000001-0000-0000-C000-000000000046"), activateId = new("7FEE9E9A-4A89-47a6-899C-B6A53A70FB67");
        nint factory, raw;
        Assert.Equal(0, get(&clsid, &factoryId, &factory));
        Assert.Equal(0, ((delegate* unmanaged<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[3])(factory, 0, &activateId, &raw));
        return (factory, raw, () => canUnloadPtr());
    }
}
