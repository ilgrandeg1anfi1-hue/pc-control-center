using Pcc.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Pcc.Apps;

/// What is playing (Spotify, browsers with YouTube, …) via GlobalSystemMediaTransportControls, pushed to clients as "media".
public sealed class Media(Hub hub, Mode mode, ILogger<Media> log) : BackgroundService
{
    public sealed record Session(string Id, string App, string? Title, string? Artist, string? Album, string Status, double Position, double Duration,
        bool CanPlay, bool CanPause, bool CanNext, bool CanPrev, bool CanSeek, bool HasArt, bool Current);

    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    readonly Dictionary<string, (byte[] Bytes, string ContentType)> _art = [];
    List<Session> _state = [];

    public List<Session> State => _state;
    public (byte[] Bytes, string ContentType)? Art(string id) { lock (_art) return _art.TryGetValue(id, out var a) ? a : null; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            // At early user logon the WinRT media broker may not be ready yet: retry with backoff instead of giving up for the session.
            int[] backoff = [2, 5, 15, 30];
            var attempt = 0;
            while (_mgr is null && !ct.IsCancellationRequested)
            {
                await mode.WaitActive(ct);
                try { _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    if (attempt == 0) log.LogWarning(e, "GSMTC unavailable at startup, retrying");
                    else log.LogDebug(e, "GSMTC retry {attempt}", attempt);
                    var secs = backoff[Math.Min(attempt++, backoff.Length - 1)];
                    await Task.Delay(TimeSpan.FromSeconds(secs), ct);
                }
            }
            if (_mgr is null) return;
            if (attempt > 0) log.LogInformation("GSMTC became available after {attempts} retries", attempt);
            // events are unreliable across apps (some never fire timeline updates): poll once a second when viewed, 5s when idle
            var last = "";
            while (!ct.IsCancellationRequested)
            {
                await mode.WaitActive(ct);
                try
                {
                    _state = await Read();
                    var key = string.Join("|", _state.Select(s => $"{s.Id}{s.Title}{s.Status}{(int)s.Position}{s.HasArt}"));
                    if (key != last) { last = key; hub.Broadcast("media", _state); }
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogDebug(e, "media poll"); }
                await Task.Delay(TimeSpan.FromSeconds(mode.HasViewers ? 1 : 5), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    async Task<List<Session>> Read()
    {
        var current = _mgr!.GetCurrentSession()?.SourceAppUserModelId;
        var list = new List<Session>();
        var props = new Dictionary<string, Props>();
        foreach (var s in _mgr.GetSessions())
        {
            try
            {
                var id = s.SourceAppUserModelId;
                var pb = s.GetPlaybackInfo();
                if (pb?.Controls is not { } c) continue;
                var tl = s.GetTimelineProperties();
                var pos = tl.Position;
                if (pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && tl.LastUpdatedTime.Year > 2000)
                    pos += DateTimeOffset.Now - tl.LastUpdatedTime; // apps update the timeline only now and then
                var dur = (tl.EndTime - tl.StartTime).TotalSeconds;
                // reading the media properties every second allocated native memory the GC does not see (~0.3 MB/s while music plays,
                // freed only by finalizers: the installed helper reached 580 MB before a collection). Read again when the track looks
                // different (status or duration) and every 10 s for what that misses.
                var track = $"{pb.PlaybackStatus}|{(int)dur}";
                if (!_props.TryGetValue(id, out var m) || m.Track != track || Environment.TickCount64 - m.At > 10_000)
                {
                    GlobalSystemMediaTransportControlsSessionMediaProperties? p = null;
                    try { p = await s.TryGetMediaPropertiesAsync(); } catch { }
                    var art = p?.Thumbnail is not null && await LoadArt(id, p);
                    m = new Props(Blank(p?.Title), Blank(p?.Artist), Blank(p?.AlbumTitle), art, track, Environment.TickCount64);
                }
                props[id] = m;
                list.Add(new Session(id, AppName(id), m.Title, m.Artist, m.Album, pb.PlaybackStatus.ToString().ToLowerInvariant(),
                    dur > 0 ? Math.Clamp(pos.TotalSeconds, 0, dur) : Math.Max(0, pos.TotalSeconds), Math.Max(0, dur),
                    c.IsPlayEnabled, c.IsPauseEnabled, c.IsNextEnabled, c.IsPreviousEnabled, c.IsPlaybackPositionEnabled && dur > 0, m.HasArt, id == current));
            }
            catch { } // session closing mid-poll must not abort remaining sessions
        }
        _props = props; // only the sessions still open
        lock (_art)
        {
            foreach (var stale in _art.Keys.Where(k => !props.ContainsKey(k)).ToList()) _art.Remove(stale);
            foreach (var stale in _artKey.Keys.Where(k => !props.ContainsKey(k)).ToList()) _artKey.Remove(stale);
        }
        return list.OrderByDescending(s => s.Current).ToList();
    }

    sealed record Props(string? Title, string? Artist, string? Album, bool HasArt, string Track, long At);
    Dictionary<string, Props> _props = [];

    readonly Dictionary<string, string> _artKey = [];

    async Task<bool> LoadArt(string id, GlobalSystemMediaTransportControlsSessionMediaProperties p)
    {
        var key = p.Title + "|" + p.Artist + "|" + p.AlbumTitle;
        lock (_art) if (_artKey.GetValueOrDefault(id) == key) return _art.ContainsKey(id);
        try
        {
            using var stream = await p.Thumbnail.OpenReadAsync();
            if (stream.Size is 0 or > 2 * 1024 * 1024) { lock (_art) { _art.Remove(id); _artKey[id] = key; } return false; }
            using var reader = new DataReader(stream);
            var loaded = await reader.LoadAsync((uint)stream.Size);
            if (loaded == 0) { lock (_art) { _art.Remove(id); _artKey[id] = key; } return false; }
            var bytes = new byte[loaded];
            reader.ReadBytes(bytes);
            var ct = SafeImageMime(stream.ContentType, bytes);
            lock (_art) { _art[id] = (bytes, ct); _artKey[id] = key; }
            return true;
        }
        catch { lock (_art) { _art.Remove(id); _artKey[id] = key; } return false; }
    }

    internal static string SafeImageMime(string? mime, byte[] bytes)
    {
        if (mime is "image/png" or "image/jpeg" or "image/webp" or "image/gif" or "image/bmp"
            || string.Equals(mime, "image/png", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mime, "image/jpeg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mime, "image/webp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mime, "image/gif", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mime, "image/bmp", StringComparison.OrdinalIgnoreCase))
            return mime!.ToLowerInvariant();
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50) return "image/png";
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50) return "image/webp";
        if (bytes.Length >= 3 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return "image/gif";
        if (bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D) return "image/bmp";
        return "image/jpeg";
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    static string AppName(string aumid) => aumid.ToLowerInvariant() switch
    {
        var a when a.Contains("spotify") => "Spotify",
        var a when a.Contains("chrome") => "Chrome",
        var a when a.Contains("msedge") => "Edge",
        var a when a.Contains("firefox") => "Firefox",
        var a when a.Contains("brave") => "Brave",
        var a when a.Contains("opera") => "Opera",
        var a when a.Contains("vlc") => "VLC",
        var a when a.Contains("zunemusic") || a.Contains("media") => "Media player",
        _ => PackageName(aumid) ?? aumid.Split('!')[0].Split('_')[0].Replace(".exe", "", StringComparison.OrdinalIgnoreCase),
    };

    static readonly Dictionary<string, string?> Names = [];

    // Store apps report "Publisher.App_hash!App": ask the package for its display name
    static string? PackageName(string aumid)
    {
        if (!aumid.Contains('!')) return null;
        var family = aumid.Split('!')[0];
        lock (Names) if (Names.TryGetValue(family, out var n)) return n;
        string? name = null;
        try { name = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", family).FirstOrDefault()?.DisplayName; } catch { }
        lock (Names) Names[family] = name;
        return name;
    }

    /// The error to show, or null. A given app that has closed is an error: acting on whatever else plays would surprise.
    public async Task<string?> Control(string id, string action, double? position)
    {
        var s = id.Length > 0 ? _mgr?.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId == id) : _mgr?.GetCurrentSession();
        if (s is null) return "The app is no longer playing";
        if (action == "seek" && (position is not { } pos || !double.IsFinite(pos) || pos < 0 || pos > 86400 * 7))
            return "Invalid position";
        try
        {
            var ok = action switch
            {
                "toggle" => await s.TryTogglePlayPauseAsync(),
                "play" => await s.TryPlayAsync(),
                "pause" => await s.TryPauseAsync(),
                "next" => await s.TrySkipNextAsync(),
                "prev" => await s.TrySkipPreviousAsync(),
                "seek" when position is { } p => await s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(p).Ticks),
                _ => false,
            };
            return ok ? null : "Command not accepted by the app";
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException)
        {
            return "The app is no longer playing";
        }
    }
}
