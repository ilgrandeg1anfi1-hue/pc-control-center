using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Pcc;

/// The PC's own window (user helper, tray STA thread): the web UI in WebView2. Closing or minimizing hides it to the tray
/// (no taskbar entry) and suspends the page; while paused a hidden window is disposed to free its memory.
/// Without the WebView2 runtime the UI opens in the default browser.
public static class AppWindow
{
    static Form? _form;
    static WebView2? _view;
    static System.Windows.Forms.Timer? _hiddenDisposeTimer;
    static bool _pendingPalette;
    static bool _prewarming;

    /// true when the window exists but is hidden in the tray: the tray shows "Minimizzato".
    public static bool Hidden => _form is { IsDisposed: false, Visible: false };

    static bool RuntimeAvailable()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 }; }
        catch (WebView2RuntimeNotFoundException) { return false; }
    }

    static void OpenBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// Call on the tray thread: initializes WebView2 off-screen in the background so the first open is instant (< 80 ms).
    public static void Prewarm(int port)
    {
        if (Tray.ModePaused || _form is { IsDisposed: false } || !RuntimeAvailable()) return;
        _prewarming = true;
        EnsureWindow($"http://127.0.0.1:{port}/", showNow: false);
    }

    /// Call on the tray thread.
    public static void Open(int port, bool openPalette = false)
    {
        var url = $"http://127.0.0.1:{port}/";
        if (!RuntimeAvailable()) { OpenBrowser(url); return; }
        _prewarming = false;
        if (_form is { IsDisposed: false } f)
        {
            _hiddenDisposeTimer?.Stop();
            if (_view is not null) _view.Visible = true; // resumes a suspended page
            f.ShowInTaskbar = true;
            f.Opacity = 1;
            f.Show();
            if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal;
            f.Activate();
            if (openPalette) TriggerPalette();
            return;
        }
        _pendingPalette = openPalette;
        EnsureWindow(url, showNow: true);
    }

    static void TriggerPalette()
    {
        if (_view?.CoreWebView2 is { } core)
            _ = core.ExecuteScriptAsync("window.__pccOpenPalette?.()").ContinueWith(_ => { });
        else
            _pendingPalette = true;
    }

    static void EnsureWindow(string url, bool showNow)
    {
        var form = new Form
        {
            Text = "PC Control Center", Icon = Tray.AppIcon, StartPosition = FormStartPosition.CenterScreen,
            Size = new Size(1200, 800), MinimumSize = new Size(420, 560), BackColor = Color.Black,
            ShowInTaskbar = showNow, Opacity = showNow ? 1 : 0,
        };
        var view = new WebView2
        {
            Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black,
            CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter", "WebView2"),
            },
            Source = new Uri(url),
        };
        view.CoreWebView2InitializationCompleted += (_, e) =>
        {
            if (form.IsDisposed || view.IsDisposed) return;
            if (!e.IsSuccess)
            {
                var wasPrewarm = _prewarming;
                _prewarming = false;
                if (_form == form) Close();
                else form.Dispose();
                if (!wasPrewarm) OpenBrowser(url);
                return;
            }
            // the interface keeps its size: no Ctrl+wheel, Ctrl +/- or pinch zoom, and a zoom saved by an older version goes back to 100%
            view.CoreWebView2.Settings.IsZoomControlEnabled = false;
            view.CoreWebView2.Settings.IsPinchZoomEnabled = false;
            view.ZoomFactor = 1;
            // a call uses the PC's microphone and camera: this window shows only PCC's own page, which starts them from a button
            view.CoreWebView2.PermissionRequested += (_, p) =>
            {
                if (p.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera && Uri.TryCreate(p.Uri, UriKind.Absolute, out var asker)
                    && asker.GetLeftPart(UriPartial.Authority) == new Uri(url).GetLeftPart(UriPartial.Authority)) p.State = CoreWebView2PermissionState.Allow;
            };
            view.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                if (form.IsDisposed || view.IsDisposed) return;
                if (_prewarming)
                {
                    _prewarming = false;
                    Hide();
                    return;
                }
                if (_pendingPalette)
                {
                    _pendingPalette = false;
                    TriggerPalette();
                }
            };
            // the page's full screen (button, F11) becomes the window's: borderless and over the taskbar, then back as it was
            var before = FormWindowState.Normal;
            view.CoreWebView2.ContainsFullScreenElementChanged += (_, _) =>
            {
                if (form.IsDisposed || view.IsDisposed) return;
                if (view.CoreWebView2.ContainsFullScreenElement)
                {
                    before = form.WindowState;
                    form.WindowState = FormWindowState.Normal; // a borderless window covers the taskbar only if maximized after losing its border
                    form.FormBorderStyle = FormBorderStyle.None;
                    form.WindowState = FormWindowState.Maximized;
                }
                else
                {
                    form.FormBorderStyle = FormBorderStyle.Sizable;
                    form.WindowState = before;
                }
            };
        };
        form.Controls.Add(view);
        form.FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return; // Windows shutdown, Application.Exit: really close
            e.Cancel = true;
            if (_view is not null) _view.Visible = false;
            form.Hide();
            form.BeginInvoke(new Action(Close)); // closing the window disposes WebView2 processes cleanly
        };
        form.Resize += (_, _) => { if (form.WindowState == FormWindowState.Minimized) Hide(); };
        form.FormClosed += (_, _) => { if (_form == form) { StopDisposeTimer(); _form = null; _view = null; _prewarming = false; _pendingPalette = false; } };
        _form = form;
        _view = view;
        form.Show();
        if (!showNow) form.BeginInvoke(new Action(() => { if (_prewarming && !form.IsDisposed) form.SendToBack(); }));
    }

    static void StopDisposeTimer()
    {
        if (_hiddenDisposeTimer is null) return;
        _hiddenDisposeTimer.Stop();
        _hiddenDisposeTimer.Dispose();
        _hiddenDisposeTimer = null;
    }

    static void Hide()
    {
        if (_form is not { IsDisposed: false } f) return;
        if (Tray.ModePaused) { f.Hide(); f.BeginInvoke(new Action(DisposeIfHidden)); return; } // not inside its own Resize/FormClosing handler
        // the control must turn invisible before the form: once the form is hidden, Visible=false no longer reaches WebView2,
        // and TrySuspendAsync fails on a page it still thinks is visible. Suspended: no script timers; showing it resumes it.
        if (_view is not null) _view.Visible = false;
        f.Hide();
        if (_view?.CoreWebView2 is { } core) _ = core.TrySuspendAsync().ContinueWith(_ => { });
        StopDisposeTimer();
        _hiddenDisposeTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _hiddenDisposeTimer.Tick += (_, _) => { StopDisposeTimer(); DisposeIfHidden(); };
        _hiddenDisposeTimer.Start();
    }

    /// Paused or hidden beyond grace: a hidden window goes away (its browser processes use ~100+ MB).
    public static void DisposeIfHidden()
    {
        if (Hidden) Close();
    }

    static void Close()
    {
        StopDisposeTimer();
        var v = _view;
        var f = _form;
        _form = null;
        _view = null;
        v?.Dispose();
        f?.Dispose();
    }
}
