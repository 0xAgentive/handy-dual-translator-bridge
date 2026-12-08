using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed record ForegroundProcessSnapshot(
    string ProcessHash,
    string ProcessName,
    nint WindowHandle);

internal static class ForegroundProcessObserver
{
    public static ForegroundProcessSnapshot? Capture()
    {
        var window = GetForegroundWindow();
        if (window == nint.Zero)
        {
            return null;
        }
        _ = GetWindowThreadProcessId(window, out var processId);
        if (processId == 0)
        {
            return null;
        }
        try
        {
            using var process = Process.GetProcessById((int)processId);
            var name = process.ProcessName.ToLowerInvariant();
            var identity = $"{name}|{processId}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
            return new ForegroundProcessSnapshot(hash, name, window);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
