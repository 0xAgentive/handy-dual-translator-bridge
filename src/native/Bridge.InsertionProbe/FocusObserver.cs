using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HandyLocalChromeTranslatorBridge.InsertionProbe;

internal sealed record FocusSnapshot(string? ProcessHash, bool IsTargetForeground, int EdgeVisibleWindows);

internal sealed record ForegroundTraceEntry(
    long MonotonicMilliseconds,
    string? ProcessHash,
    bool IsTargetForeground,
    bool IsEdgeProcess);

internal static class FocusObserver
{
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    public static FocusSnapshot Capture(IntPtr targetWindow)
    {
        var foreground = GetForegroundWindow();
        return new FocusSnapshot(
            ProcessHashForWindow(foreground),
            foreground == targetWindow,
            CountVisibleEdgeWindows());
    }

    public static (string? ProcessHash, bool IsEdge) DescribeWindow(IntPtr window)
    {
        if (!TryGetProcess(window, out var process))
        {
            return (null, false);
        }
        using (process)
        {
            var name = process.ProcessName.ToLowerInvariant();
            var identity = $"{name}|{process.Id}";
            return (Sha256(identity), string.Equals(name, "msedge", StringComparison.Ordinal));
        }
    }

    private static string? ProcessHashForWindow(IntPtr window) => DescribeWindow(window).ProcessHash;

    private static bool TryGetProcess(IntPtr window, out Process process)
    {
        process = null!;
        if (window == IntPtr.Zero)
        {
            return false;
        }
        _ = GetWindowThreadProcessId(window, out var processId);
        if (processId == 0)
        {
            return false;
        }
        try
        {
            process = Process.GetProcessById((int)processId);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static int CountVisibleEdgeWindows()
    {
        var count = 0;
        _ = EnumWindows((window, parameter) =>
        {
            _ = parameter;
            if (!IsWindowVisible(window) || !TryGetProcess(window, out var process))
            {
                return true;
            }
            using (process)
            {
                if (string.Equals(process.ProcessName, "msedge", StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }
            return true;
        }, IntPtr.Zero);
        return count;
    }

    private static string Sha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}

internal sealed class ForegroundTraceObserver : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WineventOutOfContext = 0x0000;
    private const int MaximumEntries = 256;
    private readonly object _sync = new();
    private readonly WinEventDelegate _callback;
    private readonly IntPtr _hook;
    private readonly Stopwatch _clock = new();
    private readonly List<ForegroundTraceEntry> _entries = [];
    private IntPtr _targetWindow;
    private bool _active;

    public ForegroundTraceObserver()
    {
        _callback = OnWinEvent;
        _hook = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            IntPtr.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext);
        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException("Windows foreground observer could not be installed.");
        }
    }

    public void BeginCase(IntPtr targetWindow)
    {
        lock (_sync)
        {
            _entries.Clear();
            _targetWindow = targetWindow;
            _clock.Restart();
            _active = true;
            AddEntry(FocusObserver.GetForegroundWindow());
        }
    }

    public IReadOnlyList<ForegroundTraceEntry> CompleteCase()
    {
        lock (_sync)
        {
            AddEntry(FocusObserver.GetForegroundWindow());
            _active = false;
            _clock.Stop();
            return _entries.ToArray();
        }
    }

    private void OnWinEvent(
        IntPtr hook,
        uint eventType,
        IntPtr window,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime)
    {
        _ = hook;
        _ = objectId;
        _ = childId;
        _ = eventThread;
        _ = eventTime;
        if (eventType != EventSystemForeground)
        {
            return;
        }
        lock (_sync)
        {
            if (_active)
            {
                AddEntry(window);
            }
        }
    }

    private void AddEntry(IntPtr window)
    {
        if (_entries.Count >= MaximumEntries)
        {
            return;
        }
        var identity = FocusObserver.DescribeWindow(window);
        var next = new ForegroundTraceEntry(
            _clock.ElapsedMilliseconds,
            identity.ProcessHash,
            window == _targetWindow,
            identity.IsEdge);
        if (_entries.Count == 0 || _entries[^1].ProcessHash != next.ProcessHash ||
            _entries[^1].IsTargetForeground != next.IsTargetForeground)
        {
            _entries.Add(next);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _active = false;
        }
        if (_hook != IntPtr.Zero)
        {
            _ = UnhookWinEvent(_hook);
        }
    }

    private delegate void WinEventDelegate(
        IntPtr hook,
        uint eventType,
        IntPtr window,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr module,
        WinEventDelegate callback,
        uint processId,
        uint threadId,
        uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
