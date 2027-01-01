using System.Drawing;
using System.Runtime.InteropServices;
using Pcc.Remote;

[Collection("alone")] // Streamer.Screen is static: a picture that starts in another test would change it meanwhile
public class CaretTests
{
    /// A text box on a desktop of its own, which nobody sees: the caret is told where it is, and follows what is written.
    [Fact]
    public void The_caret_of_a_text_box_is_found_on_the_screen()
    {
        var desk = CreateDesktop("pcc-test-" + Guid.NewGuid().ToString("N"), 0, 0, 0, 0x10000000, 0);
        Assert.NotEqual(0, desk);
        Rectangle? before = null, after = null, none = null, box = null;
        var t = new Thread(() =>
        {
            Assert.True(SetThreadDesktop(desk));
            using var form = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(100, 100, 500, 300) };
            var text = new TextBox { Multiline = true, Dock = DockStyle.Fill, Text = "uno due" };
            var button = new Button { Dock = DockStyle.Bottom };
            form.Controls.AddRange([text, button]);
            form.Shown += (_, _) =>
            {
                box = text.RectangleToScreen(text.ClientRectangle);
                text.Focus(); text.SelectionStart = 3;
                before = Caret.Read(GetCurrentThreadId());
                text.AppendText(" tre quattro");
                after = Caret.Read(GetCurrentThreadId());
                button.Focus();
                none = Caret.Read(GetCurrentThreadId());
                form.Close();
            };
            Application.Run(form);
        });
        t.SetApartmentState(ApartmentState.MTA); // an STA thread has a window of its own already, and could not change desktop
        t.Start();
        Assert.True(t.Join(20000));
        CloseDesktop(desk);
        Assert.True(box!.Value.Contains(before!.Value.Location), $"{before} in {box}");
        Assert.InRange(before.Value.Height, 8, 60);
        Assert.True(after!.Value.X > before.Value.X + 20 && after.Value.Y == before.Value.Y, $"{before} then {after}");
        Assert.Null(none); // a button is not written in
    }

    /// The picture starts after the keyboard was opened, or goes to another monitor: where one is writing is told again, though it has not moved.
    [Fact]
    public void The_place_is_told_again_when_the_picture_changes_monitor()
    {
        var before = Streamer.Screen;
        using var stop = new CancellationTokenSource();
        using var told = new SemaphoreSlim(0);
        try
        {
            foreach (var x in (int[])[-9000, -8000]) // nobody's monitors
            {
                Streamer.Screen = (x, 0, 100, 100);
                if (x == -9000) Caret.Watch(_ => { if (Streamer.Screen.X == -8000) told.Release(); }, stop.Token);
                Thread.Sleep(500);
            }
            Assert.True(told.Wait(5000));
        }
        finally { stop.Cancel(); Streamer.Screen = before; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr desk);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desk);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
