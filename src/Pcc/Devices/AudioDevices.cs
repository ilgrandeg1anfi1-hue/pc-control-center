using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Pcc.Core;

namespace Pcc.Devices;

/// The PC's audio outputs and inputs, and which one Windows uses. In the user helper: the choice belongs to the signed-in user.
public static class AudioDevices
{
    public sealed record Device(string Id, string Name, bool Default);
    public sealed record State(IReadOnlyList<Device> Outputs, IReadOnlyList<Device> Inputs);
    public sealed record DefaultReq(string? Id);

    static readonly Lock WatchGate = new();
    static readonly MMDeviceEnumerator Watched = new();
    static MMDeviceNotificationClient? _watch; // for the life of the process

    public static void Map(WebApplication app)
    {
        var hub = app.Services.GetRequiredService<Hub>();
        var mode = app.Services.GetRequiredService<Mode>();
        Watch(() => { if (!mode.Paused) hub.Broadcast("audio", new { }); });
        app.MapGet("/api/u/audio", () => Get());
        app.MapPost("/api/u/audio/default", (DefaultReq r) => SetDefault(r.Id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(Get()));
    }

    /// One call after each burst of changes: plugging in a device raises several.
    static void Watch(Action changed)
    {
        // events come on a Windows audio thread that must not be blocked: the timer does the work elsewhere
        var later = new System.Threading.Timer(_ => changed());
        void Soon() => later.Change(300, Timeout.Infinite);
        lock (WatchGate)
        {
            _watch = Watched.CreateNotificationClient(false);
            _watch.DefaultDeviceChanged += (_, _) => Soon();
            _watch.DeviceStateChanged += (_, _) => Soon();
            _watch.DeviceAdded += (_, _) => Soon();
            _watch.DeviceRemoved += (_, _) => Soon();
        }
    }

    public static State Get()
    {
        using var en = new MMDeviceEnumerator();
        return new(List(en, DataFlow.Render), List(en, DataFlow.Capture));
    }

    static List<Device> List(MMDeviceEnumerator en, DataFlow flow)
    {
        string? chosen = null;
        if (en.TryGetDefaultAudioEndpoint(flow, Role.Multimedia, out var d)) using (d) chosen = d!.ID;
        var list = new List<Device>();
        foreach (var dev in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
            using (dev)
                try { list.Add(new(dev.ID, dev.FriendlyName, dev.ID == chosen)); }
                catch (COMException) { } // unplugged while listing
        return list;
    }

    static string? SetDefault(string? id)
    {
        var now = Get();
        if (!now.Outputs.Concat(now.Inputs).Any(d => d.Id == id)) return "Device not found";
        var policy = (IPolicyConfig)new PolicyConfig();
        try
        {
            foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
                if (policy.SetDefaultEndpoint(id!, (int)role) is < 0 and var hr) return $"Windows refused the change (0x{hr:X8})";
            return null;
        }
        finally { Marshal.ReleaseComObject(policy); }
    }

    // not documented by Microsoft, but what every audio switcher uses: Windows has no public call for this
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfig;

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        // only the order matters: never called
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod();
        void SetProcessingPeriod(); void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
