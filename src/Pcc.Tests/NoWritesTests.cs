using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc;
using Pcc.Auth;
using Pcc.Core;
using Pcc.Jobs;

namespace Pcc.Tests;

/// What happens while the database cannot be written for a few seconds (disk full, another process holding it).
[Collection("server")]
public sealed class NoWritesTests
{
    static string Temp() => Directory.CreateTempSubdirectory("pcc-test-db-").FullName;

    /// Every write by anybody else fails with "database is locked" after the 5 s of DefaultTimeout, reads go on: as with a full disk.
    static IDisposable NoWrites(Db db)
    {
        var c = db.Open();
        Db.Exec(c, "begin immediate");
        return new Undo(() => { Db.Exec(c, "rollback"); c.Dispose(); });
    }
    sealed class Undo(Action a) : IDisposable { public void Dispose() => a(); }

    // the routines' scheduler tells its errors as events: one that threw ended it until the next start of the service
    [Fact]
    public void An_event_that_cannot_be_written_does_not_stop_who_tells_it()
    {
        var db = new Db(Path.Combine(Temp(), "pcc.db"));
        var events = new Events(db, new Hub());
        using (NoWrites(db)) events.Add("warn", "routine", "lost");
        events.Add("warn", "routine", "kept");
        Assert.Equal("kept", Assert.Single(events.List()).Message);
    }

    // an installer that puts the app back up leaves it the pipe: the update looked unfinished for 30 minutes, and then failed
    [Fact]
    public async Task A_pipe_still_held_after_the_end_does_not_hold_the_result()
    {
        Assert.Equal("done", await Proc.Drain(Task.FromResult("done")));
        Assert.Equal("", await Proc.Drain(new TaskCompletionSource<string>().Task).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_session_stays_valid_when_last_seen_cannot_be_written()
    {
        var db = new Db(Path.Combine(Temp(), "pcc.db"));
        var now = DateTime.UtcNow;
        var sessions = new Sessions(db, () => now);
        var token = sessions.Create("127.0.0.1", "test", "local");
        now += TimeSpan.FromSeconds(31);
        using (NoWrites(db)) Assert.NotNull(sessions.Validate(token));
    }

    [Fact]
    public void A_dead_helper_is_replaced_even_when_the_event_cannot_be_written()
    {
        var dir = Temp();
        var db = new Db(Path.Combine(dir, "pcc.db"));
        var hub = new Hub();
        var helpers = new Helpers(new Options("service", dir, 1, dir), hub, new Events(db, hub), db, new Mode(), NullLogger<Helpers>.Instance);
        // the guard against a crash loop keeps this test from starting a real helper
        ((Dictionary<string, DateTime>)typeof(Helpers).GetField("_lastStart", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(helpers)!)["user"] = DateTime.UtcNow.AddMinutes(1);
        var ensure = typeof(Helpers).GetMethod("Ensure", BindingFlags.NonPublic | BindingFlags.Instance)!;
        HelperConn Dead()
        {
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 7") { CreateNoWindow = true, UseShellExecute = false })!;
            p.WaitForExit();
            return HelperConn.Connect(p, "none", 1);
        }
        object? Ensure() => ensure.Invoke(helpers, [Dead(), "user", true, 1u, CancellationToken.None]);
        Assert.Null(Ensure()); // control: the dead one is dropped, the next tick starts another
        using (NoWrites(db))
        {
            var e = Record.Exception(() => Ensure());
            Assert.True(e is null, "the dead helper stays in its place: " + (e as TargetInvocationException)?.InnerException?.Message);
        }
    }
}
