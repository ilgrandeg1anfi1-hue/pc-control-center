using System.Reflection;
using System.Runtime.InteropServices;
using Pcc;
using Pcc.Core;
using Pcc.Jobs;

namespace Pcc.Tests;

/// Not beside the other tests: their jobs and sessions keep the PC awake too, from this same process.
[CollectionDefinition("alone", DisableParallelization = true)]
public sealed class Alone;

/// A task keeps the PC awake; a routine leaves that to its steps, and the pause between two of them is one.
[Collection("alone")]
public sealed class RoutineAwakeTests
{
    [DllImport("ntdll.dll")] static extern int NtQueryObject(IntPtr handle, int what, IntPtr buffer, int size, out int needed);

    /// How many times this process is asking Windows not to sleep: its own power requests. (What all the programs ask, as in AwayTests, says nothing while another one does.)
    static int Requests()
    {
        var n = 0;
        var buf = Marshal.AllocHGlobal(4096);
        try
        {
            for (nint h = 4; h < 0x20000; h += 4)
                if (NtQueryObject(h, 2 /* ObjectTypeInformation */, buf, 4096, out _) == 0 && Marshal.PtrToStringUni(Marshal.ReadIntPtr(buf, 8), Marshal.ReadInt16(buf) / 2) == "PowerRequest") n++;
            return n;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    [Theory]
    [InlineData("winget")] // control: any other job
    [InlineData("routine")]
    public async Task The_PC_does_not_fall_asleep_during_the_pause_of_a_routine(string kind)
    {
        var dir = Directory.CreateTempSubdirectory("pcc-test-awake-").FullName;
        var o = new Options("service", dir, 9, dir);
        var db = new Db(Path.Combine(dir, "pcc.db"));
        var hub = new Hub();
        using var runner = new Runner(db, hub, o);
        var before = Requests();
        if (kind == "routine")
        {
            db.Exec("insert into routines(name,trig,steps) values('Good night','manual','[{\"kind\":\"wait\",\"seconds\":3}]')");
            typeof(Routines).GetMethod("Run", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [db, runner, hub, o, new Events(db, hub), Routines.List(db).Single()]);
        }
        else runner.Start(kind, "x", async (_, ct) => { await Task.Delay(3000, ct); return 0; });
        await Task.Delay(1000);
        Assert.Equal(1, runner.RunningCount);
        var during = Requests();
        await Task.Delay(3500);
        Assert.Equal((0, before), (runner.RunningCount, Requests()));
        Assert.True(during == before + 1, "Windows may put the PC to sleep during the pause, and what comes after it (shut down, for one) comes once somebody has woken it");
    }
}
