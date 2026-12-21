using System.Runtime.InteropServices;

namespace Pcc.Core;

/// Safe Windows process mitigation policies compatible with .NET 10 JIT (CoreCLR).
/// Intentionally excludes ProcessDynamicCodePolicy (ACG) because CoreCLR JIT requires RW->RX code pages.
public static class ProcessHardening
{
    public sealed record MitigationStatus(
        bool Applied,
        string Mode,
        bool ImageLoadNoRemote,
        bool ImageLoadNoLowLabel,
        bool ExtensionPointsDisabled,
        string? Warning);

    const int ProcessImageLoadPolicy = 10;
    const int ProcessExtensionPointDisablePolicy = 6;

    // PROCESS_MITIGATION_IMAGE_LOAD_POLICY
    [StructLayout(LayoutKind.Sequential)]
    struct ImageLoadPolicy { public uint Flags; }
    const uint NoRemoteImages = 0x1;
    const uint NoLowMandatoryLabelImages = 0x2;

    // PROCESS_MITIGATION_EXTENSION_POINT_DISABLE_POLICY
    [StructLayout(LayoutKind.Sequential)]
    struct ExtensionPointDisablePolicy { public uint Flags; }
    const uint DisableExtensionPoints = 0x1;

    static volatile MitigationStatus _status = new(false, "none", false, false, false, null);

    public static MitigationStatus Status => _status;

    /// Applies defense-in-depth mitigations appropriate for the given PCC process mode.
    /// Never throws: logs/records any OS refusal so startup remains resilient on older Windows builds.
    public static MitigationStatus Apply(string mode, bool disableExtensionPoints = false)
    {
        if (!OperatingSystem.IsWindows())
            return _status = new(false, mode, false, false, false, "non-windows");

        bool noRemote = false, noLowLabel = false, extDisabled = false;
        var warnings = new List<string>();

        // Safe for service, user, desktop, and portable: blocks DLL loads from UNC shares and low-integrity files.
        var img = new ImageLoadPolicy { Flags = NoRemoteImages | NoLowMandatoryLabelImages };
        if (SetProcessMitigationPolicy(ProcessImageLoadPolicy, ref img, (nuint)Marshal.SizeOf<ImageLoadPolicy>()))
        {
            noRemote = true;
            noLowLabel = true;
        }
        else
        {
            warnings.Add($"ImageLoadPolicy err={Marshal.GetLastPInvokeError()}");
        }

        // Disable legacy AppInit_DLLs/IME/WinEvent extension points only on headless service processes
        // (avoids breaking WebView2/UI hooks or display drivers in user/desktop helpers).
        if (disableExtensionPoints && mode is "service")
        {
            var ext = new ExtensionPointDisablePolicy { Flags = DisableExtensionPoints };
            if (SetProcessMitigationPolicy(ProcessExtensionPointDisablePolicy, ref ext, (nuint)Marshal.SizeOf<ExtensionPointDisablePolicy>()))
                extDisabled = true;
            else
                warnings.Add($"ExtensionPointDisablePolicy err={Marshal.GetLastPInvokeError()}");
        }

        return _status = new(
            noRemote || noLowLabel || extDisabled,
            mode,
            noRemote,
            noLowLabel,
            extDisabled,
            warnings.Count > 0 ? string.Join("; ", warnings) : null);
    }

    /// Queries the live kernel state of ProcessImageLoadPolicy for self-verification/tests.
    public static (bool Ok, bool NoRemote, bool NoLowLabel) QueryImageLoadPolicy()
    {
        if (!OperatingSystem.IsWindows()) return (false, false, false);
        var img = new ImageLoadPolicy();
        if (!GetProcessMitigationPolicy(GetCurrentProcess(), ProcessImageLoadPolicy, out img, (nuint)Marshal.SizeOf<ImageLoadPolicy>()))
            return (false, false, false);
        return (true, (img.Flags & NoRemoteImages) != 0, (img.Flags & NoLowMandatoryLabelImages) != 0);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessMitigationPolicy(int mitigationPolicy, ref ImageLoadPolicy lpBuffer, nuint dwLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessMitigationPolicy(int mitigationPolicy, ref ExtensionPointDisablePolicy lpBuffer, nuint dwLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessMitigationPolicy(IntPtr hProcess, int mitigationPolicy, out ImageLoadPolicy lpBuffer, nuint dwLength);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();
}
