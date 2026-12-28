using System.Diagnostics;
using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc;
using Pcc.Core;
using Pcc.Jobs;

namespace Pcc.Tests;

/// The routines "when the PC starts" that need somebody signed in, while nobody is yet.
[Collection("server")]
public sealed class BootRoutinesTests
{
    /// Counts the programs the routine would open: nothing is opened.
    static async Task<int> Launches(Func<Db, Action, Task> beforeSignIn)
    {
        var dir = Directory.CreateTempSubdirectory("pcc-test-boot-").FullName;
        var count = 0;
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        b.Logging.ClearProviders();
        var fake = b.Build();
        fake.Map("/{**all}", () => { Interlocked.Increment(ref count); return Results.Ok(new { }); });
        await fake.StartAsync();
        var o = new Options("service", dir, new Uri(fake.Urls.First()).Port, dir);
        var db = new Db(Path.Combine(dir, "pcc.db"));
        var hub = new Hub();
        var events = new Events(db, hub);
        var runner = new Runner(db, hub, o);
        var helpers = new Helpers(o, hub, events, db, new Mode(), NullLogger<Helpers>.Instance); // not hosted: it starts no process
        using var stop = new CancellationTokenSource();
        try
        {
            db.Exec("insert into routines(name,trig,steps) values('Test','boot','[{\"kind\":\"launch\",\"id\":\"test\"}]')");
            var run = typeof(Routines).GetMethod("RunBoot", BindingFlags.NonPublic | BindingFlags.Static)!;
            void Start() => run.Invoke(null, [db, runner, hub, o, events, helpers, stop.Token]);
            Start();
            await beforeSignIn(db, Start);
            Assert.Equal(0, count);
            var signedIn = HelperConn.Connect(Process.GetCurrentProcess(), "none", 1); // only looked at, never called
            typeof(Helpers).GetProperty(nameof(Helpers.User))!.SetValue(helpers, signedIn);
            await Task.Delay(6000); // up to 2 s to see it, 3 s of calm
            return count;
        }
        finally { stop.Cancel(); await fake.StopAsync(); }
    }

    [Fact]
    public async Task It_opens_its_program_once_somebody_signs_in() => Assert.Equal(1, await Launches((_, _) => Task.Delay(500))); // control

    [Fact]
    public async Task One_switched_off_before_the_sign_in_does_not_run() => Assert.Equal(0, await Launches((db, _) => { db.Exec("update routines set enabled=0"); return Task.CompletedTask; }));

    [Fact]
    public async Task Two_starts_with_nobody_signed_in_run_it_once() => Assert.Equal(1, await Launches(async (_, start) => { await Task.Delay(1000); start(); }));
}
