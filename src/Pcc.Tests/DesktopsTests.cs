using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc.Core;

public class DesktopsTests
{
    [Fact]
    public async Task Each_device_has_its_own_process_and_comes_back_to_it()
    {
        var started = new List<Process>();
        var fails = false;
        HelperConn Start()
        {
            if (fails) throw new System.ComponentModel.Win32Exception();
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            started.Add(p);
            return HelperConn.Connect(Process.GetProcessById(p.Id), "unused", (uint)started.Count);
        }
        var d = new Desktops(Start, NullLogger.Instance, TimeSpan.FromMilliseconds(300));
        try
        {
            var phone = d.Take("phone");
            Assert.Null(phone.Extra); // the usual process
            var tablet = d.Take("tablet");
            var laptop = d.Take("laptop");
            Assert.Equal(2, started.Count);
            Assert.NotSame(tablet, laptop);

            // back before the PC has noticed that it had left
            Assert.Same(tablet, d.Take("tablet"));
            d.Leave(tablet);
            await Task.Delay(500);
            Assert.Equal(2, d.Extras.Length); // still there

            // one more than a monitor allows: who came first gives way
            var tv = d.Take("tv");
            Assert.Same(phone, d.Take("fifth"));
            d.Leave(phone); // the phone, sent away
            Assert.Same(tablet, d.Take("phone"));
            Assert.Equal(3, started.Count);

            // gone for good, its process ends a little later; coming back in the meantime keeps it
            d.Leave(laptop);
            d.Leave(tv);
            await Task.Delay(100);
            Assert.Same(tv, d.Take("tv"));
            await Task.Delay(500);
            Assert.True(started[1].WaitForExit(10_000)); // ending a process takes longer on a busy PC
            Assert.False(started[2].HasExited);

            // no more processes to be had, or one that died: the devices still get a place
            fails = true;
            Assert.NotNull(d.Take("laptop"));
            started[2].Kill();
            started[2].WaitForExit();
            fails = false;
            Assert.NotSame(tv, d.Take("tv"));
            Assert.Equal(3, started.Count); // it died as soon as it started: not another one at every attempt of the page
            d.Only(99); // another user is at the PC
            Assert.Empty(d.Extras);
        }
        finally { foreach (var p in started) { try { p.Kill(); } catch (InvalidOperationException) { } p.Dispose(); } }
    }
}
