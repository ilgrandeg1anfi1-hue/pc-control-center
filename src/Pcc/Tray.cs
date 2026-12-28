using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Pcc;

/// Notification-area icon in the user helper: mode (active/paused), open UI, block/unblock remote access, setup code, password reset.
/// The service polls /api/u/tray/sync every 2 s (30 s while paused, and at once when Notify asks): it sends its state and collects pending requests.
public static class Tray
{
    static readonly Lock Gate = new();
    static string? _code;
    static long _pausedUntil;
    static int _port;
    static long? _pendingPause;
    static bool _codeShown, _disconnect;
    static string? _remote, _webcam, _phone;
    static NotifyIcon? _icon;
    static Core.Mode? _mode;
    static Core.Hub? _hub;
    static object? _pendingMode;
    static Control? _ui; // marshals calls onto the tray thread
    static Icon? _appIcon;

    public static Icon AppIcon => _appIcon ??= MakeIcon();
    public static bool ModePaused => _mode?.Paused == true;

    public record SyncReq(string? SetupCode, long PausedUntil, int Port, string? Remote = null, string? Webcam = null, string? Phone = null, string? Mode = null, long? Until = null, bool? Viewers = null);

    public static void MapSync(WebApplication app) => app.MapPost("/api/u/tray/sync", (SyncReq r) =>
    {
        _mode ??= app.Services.GetRequiredService<Core.Mode>();
        _mode.HasViewers = r.Viewers ?? true;
        _hub ??= app.Services.GetRequiredService<Core.Hub>();
        long? pause;
        object? mode;
        bool showCode, disconnect;
        string? started = null;
        lock (Gate)
        {
            var before = _remote?.Split(", ") ?? [];
            if (r.Remote?.Split(", ").Except(before).FirstOrDefault() is { } newcomer) started = $"Remote desktop in use by {newcomer}";
            if (r.Webcam is not null && _webcam is null) started = $"Webcam in use by {r.Webcam}";
            if (r.Phone is not null && _phone is null) started = $"Phone microphone, speaker or camera in use by {r.Phone}";
            _remote = r.Remote;
            _webcam = r.Webcam;
            _phone = r.Phone;
            disconnect = _disconnect;
            _disconnect = false;
            _code = r.SetupCode;
            _pausedUntil = r.PausedUntil;
            _port = r.Port;
            pause = _pendingPause;
            _pendingPause = null;
            mode = _pendingMode;
            _pendingMode = null;
            // a request not yet applied by the service wins over the state it sent before it
            if (mode is null) _mode.Mirror(r.Mode == "paused", r.Until);
            showCode = _code is not null && !_codeShown;
            if (showCode) _codeShown = true;
        }
        var shouldDisposeHidden = _mode?.Paused == true;
        // NotifyIcon belongs to the tray thread: this runs on a request thread (best-effort, never fail sync after consuming flags)
        PostUi(() =>
        {
            if (shouldDisposeHidden) AppWindow.DisposeIfHidden();
            if (_icon is not { } i) return;
            if (showCode) i.ShowBalloonTip(15000, "PC Control Center", $"Set up phone access with code {Pretty(r.SetupCode!)}", ToolTipIcon.Info);
            if (started is not null) i.ShowBalloonTip(8000, "PC Control Center", started + ". To end it: tray icon → Disconnect.", ToolTipIcon.Info);
            i.Text = r.Remote is not null || r.Webcam is not null || r.Phone is not null ? "PC Control Center: remote session active" : "PC Control Center";
        });
        return new { pause, disconnect, mode };
    });

    public record CallReq(string? From);

    static System.Media.SoundPlayer? _ring; // tray thread
    static System.Windows.Forms.Timer? _ringEnd;

    /// A device calls the PC: it rings, and the window opens on the call. Null: answered or over.
    public static void MapCall(WebApplication app) => app.MapPost("/api/u/tray/call", (CallReq r) =>
    {
        PostUi(() =>
        {
            StopRing();
            if (r.From is null) return;
            _icon?.ShowBalloonTip(15000, "PC Control Center", $"Incoming call from {r.From}", ToolTipIcon.Info);
            var wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Ring05.wav");
            if (File.Exists(wav))
                try { _ring = new(wav); _ring.PlayLooping(); }
                catch (Exception e) when (e is InvalidOperationException or IOException) { }
            _ringEnd = new() { Interval = Devices.Calls.RingMs };
            _ringEnd.Tick += (_, _) => StopRing();
            _ringEnd.Start();
            OpenUi();
        });
        return Results.Ok();
    });

    static void StopRing()
    {
        _ring?.Stop(); _ring?.Dispose(); _ring = null;
        _ringEnd?.Dispose(); _ringEnd = null;
    }

    static void PostUi(Action action)
    {
        var ui = _ui;
        if (ui is not { IsDisposed: false, IsHandleCreated: true }) return;
        try { ui.BeginInvoke(action); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    static string Pretty(string code) => code.Length == 8 ? code[..4] + "-" + code[4..] : code;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    const int HotkeyId = 0x5043;
    const uint ModAlt = 0x0001, ModControl = 0x0002, ModNoRepeat = 0x4000, VkSpace = 0x20;
    const int WmHotkey = 0x0312;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    sealed class HotkeyControl(Action onHotkey) : Control
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam == (IntPtr)HotkeyId) onHotkey();
            base.WndProc(ref m);
        }
    }

    public static void Start(Options o, IHostApplicationLifetime life)
    {
        _port = o.Port;
        var t = new Thread(() =>
        {
            Application.EnableVisualStyles();
            using var ui = new HotkeyControl(() => OpenUi(openPalette: true));
            ui.CreateControl();
            var hotkeyRegistered = RegisterHotKey(ui.Handle, HotkeyId, ModControl | ModAlt | ModNoRepeat, VkSpace);
            using var menu = new ContextMenuStrip();
            using var icon = new NotifyIcon { Icon = AppIcon, Text = "PC Control Center", Visible = true, ContextMenuStrip = menu };
            _icon = icon;
            _ui = ui;
            menu.Opening += (_, _) => Build(menu);
            icon.DoubleClick += (_, _) => OpenUi();
            using var reg = life.ApplicationStopping.Register(() => PostUi(Application.Exit));
            try { Application.Run(); }
            finally
            {
                if (hotkeyRegistered) UnregisterHotKey(ui.Handle, HotkeyId);
                _ui = null;
                _icon = null;
                icon.Visible = false;
                ClearItems(menu);
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
    }

    static void ClearItems(ContextMenuStrip m)
    {
        var old = m.Items.Cast<ToolStripItem>().ToArray();
        m.Items.Clear();
        foreach (var it in old) it.Dispose();
    }

    static void Build(ContextMenuStrip m)
    {
        string? code, remote, webcam, phone;
        long paused;
        lock (Gate) { code = _code; paused = _pausedUntil; remote = _remote; webcam = _webcam; phone = _phone; }
        ClearItems(m);
        var modePaused = _mode?.Paused == true;
        var until = _mode?.Until;
        m.Items.Add(new ToolStripMenuItem(modePaused
            ? until is { } u ? $"Paused until {DateTimeOffset.FromUnixTimeMilliseconds(u).LocalDateTime:HH:mm}" : "Paused"
            : AppWindow.Hidden ? "Minimized" : "Active") { Enabled = false });
        if (remote is not null) m.Items.Add(new ToolStripMenuItem($"Remote desktop in use by {remote}") { Enabled = false });
        if (webcam is not null) m.Items.Add(new ToolStripMenuItem($"Webcam in use by {webcam}") { Enabled = false });
        if (phone is not null) m.Items.Add(new ToolStripMenuItem($"Phone devices in use by {phone}") { Enabled = false });
        if (remote is not null || webcam is not null || phone is not null) m.Items.Add("Disconnect remote session", null, (_, _) => { lock (Gate) _disconnect = true; Notify(); });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Open PC Control Center", null, (_, _) => OpenUi());
        m.Items.Add("Quick command (Ctrl+Alt+Space)", null, (_, _) => OpenUi(openPalette: true));
        if (modePaused) m.Items.Add("Resume", null, (_, _) => RequestMode(null));
        else
        {
            var pause = new ToolStripMenuItem("Pause");
            pause.DropDownItems.Add("15 minutes", null, (_, _) => RequestMode(15));
            pause.DropDownItems.Add("1 hour", null, (_, _) => RequestMode(60));
            pause.DropDownItems.Add("2 hours", null, (_, _) => RequestMode(120));
            pause.DropDownItems.Add("Until resumed", null, (_, _) => RequestMode(0));
            m.Items.Add(pause);
        }
        m.Items.Add(new ToolStripSeparator());
        if (code is not null)
            m.Items.Add($"Setup code: {Pretty(code)}", null, (_, _) =>
                MessageBox.Show($"Open PC Control Center on the phone and enter this code:\n\n{Pretty(code)}\n\nThe code can be used only once.", "PC Control Center", MessageBoxButtons.OK, MessageBoxIcon.Information));
        if (paused > Now)
            m.Items.Add(paused > Now + 3600 * 24 * 365 ? "Unblock remote access" : $"Unblock remote access (blocked until {DateTimeOffset.FromUnixTimeSeconds(paused).LocalDateTime:HH:mm})", null, (_, _) => RequestPause(0));
        else
        {
            var block = new ToolStripMenuItem("Block remote access");
            block.DropDownItems.Add("For 15 minutes", null, (_, _) => RequestPause(Now + 15 * 60));
            block.DropDownItems.Add("For 1 hour", null, (_, _) => RequestPause(Now + 3600));
            block.DropDownItems.Add("Until unblocked", null, (_, _) => RequestPause(long.MaxValue / 2));
            m.Items.Add(block);
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Reset password…", null, (_, _) => ResetPassword());
    }

    /// minutes: null = resume, 0 = pause until resumed. Applied locally at once so the menu shows it before the next sync.
    static void RequestMode(int? minutes)
    {
        lock (Gate) _pendingMode = minutes is null ? new { mode = "active" } : new { mode = "paused", minutes = minutes > 0 ? minutes : null };
        if (minutes is null) _mode?.Resume(); else _mode?.Pause(minutes > 0 ? minutes : null);
        Notify();
    }

    static void RequestPause(long until)
    {
        lock (Gate) { _pendingPause = until; _pausedUntil = until; }
        Notify();
    }

    /// Asks the service to sync now instead of at its next poll.
    static void Notify() => _hub?.Broadcast("__tray", new { });

    static void OpenUi(bool openPalette = false)
    {
        int port;
        lock (Gate) port = _port;
        AppWindow.Open(port, openPalette);
    }

    static int _resetting;

    static void ResetPassword()
    {
        if (Interlocked.CompareExchange(ref _resetting, 1, 0) != 0) return;
        if (MessageBox.Show("The current password will be deleted and all devices will be disconnected. You can then choose a new one with a one-time code.\n\nAdministrator permission is required.",
                "Reset password", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
        {
            Interlocked.Exchange(ref _resetting, 0);
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "reset-password") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
                if (p is not null)
                {
                    p.WaitForExit();
                    if (p.ExitCode == 0) lock (Gate) _codeShown = false; // show the new code
                }
            }
            catch (System.ComponentModel.Win32Exception) { } // UAC cancelled
            finally { Interlocked.Exchange(ref _resetting, 0); }
        });
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var blue = new Pen(Color.FromArgb(10, 132, 255), 3.2f);
            using var white = new Pen(Color.White, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var green = new Pen(Color.FromArgb(48, 209, 88), 2.6f) { LineJoin = LineJoin.Round };
            g.DrawRectangle(blue, 3, 5, 26, 17);
            g.DrawLine(white, 10, 28, 22, 28);
            g.DrawLine(white, 16, 22, 16, 28);
            g.DrawLines(green, [new PointF(7, 17), new PointF(12, 12), new PointF(16, 15), new PointF(21, 9), new PointF(25, 13)]);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
