using System.Diagnostics.Eventing.Reader;

namespace Pcc.Core;

/// When Windows last started. With Fast Startup (on by default) "Shut down" hibernates the system session: at the next power-on the service goes on
/// from where it was and the tick count too, but for whoever pressed the button the PC has started. Only the System log tells the two apart.
public static class Boot
{
    static readonly Lock Gate = new();
    static long? _fast;

    /// Unix ms of this start if it was a Fast Startup, as of the last Refresh; 0 after a full one.
    public static long Fast { get { lock (Gate) return _fast ??= ReadFast(); } }

    /// Reads the log again: worth it only after a time when nothing ran (the PC was asleep, hibernated or off).
    public static void Refresh() { var at = ReadFast(); lock (Gate) _fast = at; }

    /// Unix ms; it changes only when the PC starts again.
    public static long At() => Math.Max(Power.Away.BootTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Environment.TickCount64), Fast);

    static long ReadFast() => LastStart() is (1, var at) ? at : 0;

    /// The last start in the log: type 0 is a full one, 1 a Fast Startup. 2, back from hibernation, is not a start.
    internal static (uint Type, long At)? LastStart()
    {
        try
        {
            using var r = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]") { ReverseDirection = true });
            while (r.ReadEvent() is { } e)
                using (e)
                    if (e.Properties is [{ Value: uint type and < 2 }, ..] && e.TimeCreated is { } at) return (type, new DateTimeOffset(at).ToUnixTimeMilliseconds());
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { }
        return null;
    }
}
