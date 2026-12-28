using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Pcc.Core;

namespace Pcc.Monitoring;

/// "Tell me when it closes": the running programs whose end becomes a notification. The list is saved, since an update may restart the service meanwhile.
public sealed class Watch(Db db, Events events) : IHostedService
{
    public sealed record Item(int Pid, DateTime Start, string Name);
    public record Req(bool On);
    readonly Lock _gate = new();
    readonly List<Item> _items = [];

    public Task StartAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            try { _items.AddRange(JsonSerializer.Deserialize<List<Item>>(db.Get("watch") ?? "[]")!); } catch (JsonException) { }
            foreach (var i in _items) _ = Wait(i);
        }
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    public int[] Pids { get { lock (_gate) return [.. _items.Select(i => i.Pid)]; } }

    /// Null when done, or why it cannot be followed.
    public string? Set(int pid, bool on)
    {
        lock (_gate)
        {
            _items.RemoveAll(i => i.Pid == pid);
            if (on)
                try
                {
                    using var p = Process.GetProcessById(pid);
                    _ = p.SafeHandle; // refused here rather than while waiting, where it would look closed
                    var item = new Item(pid, p.StartTime.ToUniversalTime(), p.ProcessName);
                    _items.Add(item);
                    _ = Wait(item);
                }
                catch (ArgumentException) { return "The process is no longer running."; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return "Windows does not let this program be followed."; }
            Save();
            return null;
        }
    }

    void Save() => db.Set("watch", JsonSerializer.Serialize(_items));

    async Task Wait(Item i)
    {
        try
        {
            using var p = Process.GetProcessById(i.Pid);
            if (p.StartTime.ToUniversalTime() == i.Start) await p.WaitForExitAsync(); // otherwise another program has its number now
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { } // closed already
        await Task.Yield();
        lock (_gate)
        {
            if (!_items.Remove(i)) return; // no longer wanted
            try { Save(); } catch (Microsoft.Data.Sqlite.SqliteException) { } // the export that filled the disk is told all the same
        }
        events.Add("info", "job", $"{i.Name} has closed", notify: true);
    }
}
