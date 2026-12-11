using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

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

    public record SyncReq(string? SetupCode, long PausedUntil, int Port, string? Remote = null, string? Webcam = null, string? Phone = null, string? Mode = null, long? Until = null);

    public static void MapSync(WebApplication app) => app.MapPost("/api/u/tray/sync", (SyncReq r) =>
    {
        _mode ??= app.Services.GetRequiredService<Core.Mode>();
        _hub ??= app.Services.GetRequiredService<Core.Hub>();
        long? pause;
        object? mode;
        bool showCode, disconnect;
        string? started = null;
        lock (Gate)
        {
            if (r.Remote is not null && _remote is null) started = $"Desktop remoto in uso da {r.Remote}";
            if (r.Webcam is not null && _webcam is null) started = $"Webcam in uso da {r.Webcam}";
            if (r.Phone is not null && _phone is null) started = $"Microfono o altoparlante del telefono in uso da {r.Phone}";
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
            if (_mode.Paused) _ui?.BeginInvoke(AppWindow.DisposeIfHidden);
            showCode = _code is not null && !_codeShown;
            if (showCode) _codeShown = true;
        }
        // NotifyIcon belongs to the tray thread: this runs on a request thread
        _ui?.BeginInvoke(() =>
        {
            if (_icon is not { } i) return;
            if (showCode) i.ShowBalloonTip(15000, "PC Control Center", $"Configura l'accesso dal telefono con il codice {Pretty(r.SetupCode!)}", ToolTipIcon.Info);
            if (started is not null) i.ShowBalloonTip(8000, "PC Control Center", started + ". Per chiuderla: icona nell'area di notifica → Disconnetti.", ToolTipIcon.Info);
            i.Text = r.Remote is not null || r.Webcam is not null || r.Phone is not null ? "PC Control Center: sessione remota attiva" : "PC Control Center";
        });
        return new { pause, disconnect, mode };
    });

    static string Pretty(string code) => code.Length == 8 ? code[..4] + "-" + code[4..] : code;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static void Start(Options o, IHostApplicationLifetime life)
    {
        _port = o.Port;
        var t = new Thread(() =>
        {
            Application.EnableVisualStyles();
            _ui = new Control();
            _ui.CreateControl();
            using var icon = new NotifyIcon { Icon = AppIcon, Text = "PC Control Center", Visible = true, ContextMenuStrip = new ContextMenuStrip() };
            _icon = icon;
            icon.ContextMenuStrip.Opening += (_, _) => Build(icon.ContextMenuStrip);
            icon.DoubleClick += (_, _) => OpenUi();
            life.ApplicationStopping.Register(() => Application.Exit());
            Application.Run();
            icon.Visible = false;
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
    }

    static void Build(ContextMenuStrip m)
    {
        string? code, remote, webcam, phone;
        long paused;
        lock (Gate) { code = _code; paused = _pausedUntil; remote = _remote; webcam = _webcam; phone = _phone; }
        m.Items.Clear();
        var modePaused = _mode?.Paused == true;
        var until = _mode?.Until;
        m.Items.Add(new ToolStripMenuItem(modePaused
            ? until is { } u ? $"In pausa fino alle {DateTimeOffset.FromUnixTimeMilliseconds(u).LocalDateTime:HH:mm}" : "In pausa"
            : AppWindow.Hidden ? "Minimizzato" : "Attivo") { Enabled = false });
        if (remote is not null) m.Items.Add(new ToolStripMenuItem($"Desktop remoto in uso da {remote}") { Enabled = false });
        if (webcam is not null) m.Items.Add(new ToolStripMenuItem($"Webcam in uso da {webcam}") { Enabled = false });
        if (phone is not null) m.Items.Add(new ToolStripMenuItem($"Dispositivi del telefono in uso da {phone}") { Enabled = false });
        if (remote is not null || webcam is not null || phone is not null) m.Items.Add("Disconnetti sessione remota", null, (_, _) => { lock (Gate) _disconnect = true; Notify(); });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Apri PC Control Center", null, (_, _) => OpenUi());
        if (modePaused) m.Items.Add("Riprendi", null, (_, _) => RequestMode(null));
        else
        {
            var pause = new ToolStripMenuItem("Metti in pausa");
            pause.DropDownItems.Add("15 minuti", null, (_, _) => RequestMode(15));
            pause.DropDownItems.Add("1 ora", null, (_, _) => RequestMode(60));
            pause.DropDownItems.Add("2 ore", null, (_, _) => RequestMode(120));
            pause.DropDownItems.Add("Fino alla ripresa", null, (_, _) => RequestMode(0));
            m.Items.Add(pause);
        }
        m.Items.Add(new ToolStripSeparator());
        if (code is not null)
            m.Items.Add($"Codice di configurazione: {Pretty(code)}", null, (_, _) =>
                MessageBox.Show($"Apri PC Control Center dal telefono e inserisci questo codice:\n\n{Pretty(code)}\n\nIl codice vale una sola volta.", "PC Control Center", MessageBoxButtons.OK, MessageBoxIcon.Information));
        if (paused > Now)
            m.Items.Add(paused > Now + 3600 * 24 * 365 ? "Sblocca accesso remoto" : $"Sblocca accesso remoto (bloccato fino alle {DateTimeOffset.FromUnixTimeSeconds(paused).LocalDateTime:HH:mm})", null, (_, _) => RequestPause(0));
        else
        {
            var block = new ToolStripMenuItem("Blocca accesso remoto");
            block.DropDownItems.Add("Per 15 minuti", null, (_, _) => RequestPause(Now + 15 * 60));
            block.DropDownItems.Add("Per 1 ora", null, (_, _) => RequestPause(Now + 3600));
            block.DropDownItems.Add("Fino allo sblocco", null, (_, _) => RequestPause(long.MaxValue / 2));
            m.Items.Add(block);
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Reimposta password…", null, (_, _) => ResetPassword());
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

    static void OpenUi()
    {
        int port;
        lock (Gate) port = _port;
        AppWindow.Open(port);
    }

    static void ResetPassword()
    {
        if (MessageBox.Show("La password attuale verrà eliminata e tutti i dispositivi verranno disconnessi. Poi potrai sceglierne una nuova con un codice monouso.\n\nServe l'autorizzazione di amministratore.",
                "Reimposta password", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        try
        {
            var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "reset-password") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit();
            lock (Gate) _codeShown = false; // show the new code
        }
        catch (System.ComponentModel.Win32Exception) { } // UAC cancelled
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
