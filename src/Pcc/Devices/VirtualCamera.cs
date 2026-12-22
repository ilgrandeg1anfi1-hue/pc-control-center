using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace Pcc.Devices;

/// The Windows 11 camera "Phone webcam", which Discord, Zoom, Meet and the others list like any webcam. It exists while the user
/// helper runs. Windows' camera service (LOCAL SERVICE) loads pcc-cam.dll (src/cam) when a program opens it; that one reads the
/// pictures from the pipe served here. Nothing is sent while no program has the camera open.
public sealed class VirtualCamera(ILogger<VirtualCamera> log) : BackgroundService
{
    public const string Clsid = "{7B6E5C0A-93D4-4E0B-9C31-2D8F41A6E5B7}", Dll = "pcc-cam.dll", Name = "Phone webcam"; // Clsid: also in pcc-cam.cpp
    public const string ClsidKey = @"SOFTWARE\Classes\CLSID\" + Clsid;
    public const int W = 1280, H = 720, Size = W * H * 3 / 2; // NV12, also in pcc-cam.cpp
    // PCC_CAM_TEST = another pipe name, for dev servers beside an installed PC Control Center: pictures come out there, no camera is made
    const string RealPipe = "pcc-camera"; // also in pcc-cam.cpp
    static readonly string PipeName = Environment.GetEnvironmentVariable("PCC_CAM_TEST") ?? RealPipe;

    readonly Lock _gate = new();
    nint _device; // IMFVirtualCamera
    string? _pipeProblem = "The phone webcam is starting";
    int _viewers, _turn;
    byte[][]? _ring; // written in turn: a viewer is sent one while the next is made
    byte[]? _idle;
    volatile byte[]? _picture; // null: the waiting picture
    TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// How many readers the camera has now (Windows opens it once for all the programs).
    public int Viewers => Volatile.Read(ref _viewers);

    /// Makes the camera appear if it is not there yet. Null when it is, otherwise why not.
    public string? Ensure()
    {
        if (PipeName != RealPipe) return null;
        lock (_gate) return _device != 0 ? null : _pipeProblem ?? Create();
    }

    string? Create()
    {
        if (Environment.OSVersion.Version.Build < 22000) return "The phone webcam requires Windows 11";
        using (var k = Registry.LocalMachine.OpenSubKey(ClsidKey + @"\InprocServer32"))
            if (k?.GetValue(null) is not string dll || !File.Exists(dll)) return "The virtual camera is not installed: run the PC Control Center setup";
        try
        {
            Vortice.MediaFoundation.MediaFactory.MFStartup(false).CheckError();
            Marshal.ThrowExceptionForHR(MFCreateVirtualCamera(0, 0, 0, Name, Clsid, 0, 0, out var cam)); // software, until this process ends, this user only
            var hr = Call(cam, 36, 0); // Start
            if (hr < 0) { Marshal.Release(cam); Marshal.ThrowExceptionForHR(hr); }
            _device = cam;
            log.LogInformation("virtual camera ready");
            return null;
        }
        catch (UnauthorizedAccessException) { return "Windows does not allow apps to use cameras: Settings → Privacy & security → Camera"; }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException or SharpGen.Runtime.SharpGenException)
        {
            log.LogWarning(e, "virtual camera");
            return "Windows did not create the virtual camera: " + e.Message;
        }
    }

    /// Buffer for the next picture; hand it to Show. Larger ring + synchronized index avoids overwriting an in-flight pipe write.
    public byte[] Next()
    {
        lock (_gate)
        {
            _ring ??= Enumerable.Range(0, 8).Select(_ => new byte[Size]).ToArray();
            return _ring[_turn = (_turn + 1) % _ring.Length];
        }
    }

    /// The picture the programs see from now on; null for the waiting one.
    public void Show(byte[]? nv12)
    {
        _picture = nv12;
        Interlocked.Exchange(ref _changed, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        var acl = new PipeSecurity();
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null), PipeAccessRights.Read, AccessControlType.Allow));
        var first = PipeOptions.FirstPipeInstance; // nobody else may be serving this name
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try { pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | first, 0, 1 << 20, acl); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lock (_gate) _pipeProblem = "The phone webcam is already in use by another PC Control Center open on this PC";
                await Task.Delay(5000, ct).ContinueWith(_ => { }, TaskScheduler.Default);
                continue;
            }
            lock (_gate) _pipeProblem = null;
            if (first != 0)
            {
                first = 0;
                _ = Task.Run(Ensure, ct);
            }
            try { await pipe.WaitForConnectionAsync(ct); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { pipe.Dispose(); continue; }
            _ = Feed(pipe, ct);
        }
    }

    async Task Feed(NamedPipeServerStream pipe, CancellationToken stop)
    {
        Interlocked.Increment(ref _viewers);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task gone = Task.CompletedTask;
        try
        {
            // the reader never writes: this ends when it goes, also while there are no new pictures to send
            gone = pipe.ReadAsync(new byte[1], cts.Token).AsTask().ContinueWith(_ => cts.Cancel(), TaskScheduler.Default);
            while (true)
            {
                var changed = Volatile.Read(ref _changed).Task; // before the picture, so a newer one is never missed
                var pic = _picture ?? (_idle ??= Waiting());
                await pipe.WriteAsync(pic, cts.Token);
                await changed.WaitAsync(cts.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            Interlocked.Decrement(ref _viewers);
            pipe.Dispose(); // the read above ends too
            await gone; // it cancels cts, which must still be there
        }
    }

    /// What programs see while the phone is not sending: a dark picture that says how to start.
    static byte[] Waiting()
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        using (var big = new Font("Segoe UI", 40, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var small = new Font("Segoe UI", 26, GraphicsUnit.Pixel))
        using (var center = new StringFormat { Alignment = StringAlignment.Center })
        {
            g.Clear(Color.FromArgb(24, 24, 24));
            g.TextRenderingHint = TextRenderingHint.AntiAlias; // no ClearType: its fringes are colours
            g.DrawString(Name, big, Brushes.White, W / 2, H / 2 - 56, center);
            g.DrawString("Start it from the phone: PC Control Center → Devices", small, Brushes.DarkGray, W / 2, H / 2 + 12, center);
        }
        var frame = new byte[Size];
        frame.AsSpan(W * H).Fill(128); // greys only
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var row = new byte[W * 4];
        for (var y = 0; y < H; y++)
        {
            Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
            for (var x = 0; x < W; x++) frame[y * W + x] = (byte)(16 + row[x * 4 + 1] * 219 / 255);
        }
        bmp.UnlockBits(data);
        return frame;
    }

    public override void Dispose()
    {
        lock (_gate)
        {
            if (_device != 0) { Call(_device, 43); Marshal.Release(_device); _device = 0; } // Shutdown: the camera goes away
            _pipeProblem = "PC Control Center is closing";
        }
        base.Dispose();
    }

    // IMFVirtualCamera (mfvirtualcamera.h): IUnknown 0–2, IMFAttributes 3–32, AddDeviceSourceInfo, AddProperty, AddRegistryEntry, Start 36, … Shutdown 43
    static unsafe int Call(nint com, int slot) => ((delegate* unmanaged<nint, int>)(*(nint**)com)[slot])(com);
    static unsafe int Call(nint com, int slot, nint arg) => ((delegate* unmanaged<nint, nint, int>)(*(nint**)com)[slot])(com, arg);

    [DllImport("mfsensorgroup.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MFCreateVirtualCamera(int type, int lifetime, int access, string friendlyName, string sourceId, nint categories, uint categoryCount, out nint camera);
}
