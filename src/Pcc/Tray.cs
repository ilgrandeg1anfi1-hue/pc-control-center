using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Pcc;

/// Notification-area icon in the user helper: setup code, pause/resume remote access, password reset, open UI.
/// The service polls /api/u/tray/sync every 2 s: it sends its state and collects a pending pause request.
public static class Tray
{
    static readonly Lock Gate = new();
    static string? _code;
    static long _pausedUntil;
    static int _port;
    static long? _pendingPause;
    static bool _codeShown, _disconnect;
    static string? _remote, _webcam;
    static NotifyIcon? _icon;

    public record SyncReq(string? SetupCode, long PausedUntil, int Port, string? Remote = null, string? Webcam = null);

    public static void MapSync(WebApplication app) => app.MapPost("/api/u/tray/sync", (SyncReq r) =>
    {
        long? pause;
        bool showCode, disconnect;
        string? started = null;
        lock (Gate)
        {
            if (r.Remote is not null && _remote is null) started = $"Desktop remoto in uso da {r.Remote}";
            if (r.Webcam is not null && _webcam is null) started = $"Webcam in uso da {r.Webcam}";
            _remote = r.Remote;
            _webcam = r.Webcam;
            disconnect = _disconnect;
            _disconnect = false;
            _code = r.SetupCode;
            _pausedUntil = r.PausedUntil;
            _port = r.Port;
            pause = _pendingPause;
            _pendingPause = null;
            showCode = _code is not null && !_codeShown;
            if (showCode) _codeShown = true;
        }
        if (showCode) _icon?.ShowBalloonTip(15000, "PC Control Center", $"Configura l'accesso dal telefono con il codice {Pretty(r.SetupCode!)}", ToolTipIcon.Info);
        if (started is not null) _icon?.ShowBalloonTip(8000, "PC Control Center", started + ". Per chiuderla: icona nell'area di notifica → Disconnetti.", ToolTipIcon.Info);
        if (_icon is { } i) i.Text = r.Remote is not null || r.Webcam is not null ? "PC Control Center: sessione remota attiva" : "PC Control Center";
        return new { pause, disconnect };
    });

    static string Pretty(string code) => code.Length == 8 ? code[..4] + "-" + code[4..] : code;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static void Start(Options o, IHostApplicationLifetime life)
    {
        _port = o.Port;
        var t = new Thread(() =>
        {
            Application.EnableVisualStyles();
            using var icon = new NotifyIcon { Icon = MakeIcon(), Text = "PC Control Center", Visible = true, ContextMenuStrip = new ContextMenuStrip() };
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
        string? code, remote, webcam;
        long paused;
        lock (Gate) { code = _code; paused = _pausedUntil; remote = _remote; webcam = _webcam; }
        m.Items.Clear();
        var isPaused = paused > Now;
        m.Items.Add(new ToolStripMenuItem(isPaused
            ? paused > Now + 3600 * 24 * 365 ? "Accesso remoto in pausa" : $"Accesso remoto in pausa fino alle {DateTimeOffset.FromUnixTimeSeconds(paused).LocalDateTime:HH:mm}"
            : "Accesso remoto attivo") { Enabled = false });
        if (remote is not null) m.Items.Add(new ToolStripMenuItem($"Desktop remoto in uso da {remote}") { Enabled = false });
        if (webcam is not null) m.Items.Add(new ToolStripMenuItem($"Webcam in uso da {webcam}") { Enabled = false });
        if (remote is not null || webcam is not null) m.Items.Add("Disconnetti sessione remota", null, (_, _) => { lock (Gate) _disconnect = true; });
        m.Items.Add(new ToolStripSeparator());
        if (code is not null)
            m.Items.Add($"Codice di configurazione: {Pretty(code)}", null, (_, _) =>
                MessageBox.Show($"Apri PC Control Center dal telefono e inserisci questo codice:\n\n{Pretty(code)}\n\nIl codice vale una sola volta.", "PC Control Center", MessageBoxButtons.OK, MessageBoxIcon.Information));
        m.Items.Add("Apri nel browser", null, (_, _) => OpenUi());
        if (isPaused) m.Items.Add("Riattiva accesso remoto", null, (_, _) => RequestPause(0));
        else
        {
            var pause = new ToolStripMenuItem("Metti in pausa l'accesso remoto");
            pause.DropDownItems.Add("Per 15 minuti", null, (_, _) => RequestPause(Now + 15 * 60));
            pause.DropDownItems.Add("Per 1 ora", null, (_, _) => RequestPause(Now + 3600));
            pause.DropDownItems.Add("Fino alla riattivazione", null, (_, _) => RequestPause(long.MaxValue / 2));
            m.Items.Add(pause);
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Reimposta password…", null, (_, _) => ResetPassword());
    }

    static void RequestPause(long until)
    {
        lock (Gate) { _pendingPause = until; _pausedUntil = until; }
    }

    static void OpenUi()
    {
        int port;
        lock (Gate) port = _port;
        Process.Start(new ProcessStartInfo($"http://127.0.0.1:{port}/") { UseShellExecute = true });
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
