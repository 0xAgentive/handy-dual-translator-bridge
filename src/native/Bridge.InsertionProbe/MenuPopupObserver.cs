using System.Runtime.InteropServices;

namespace HandyLocalChromeTranslatorBridge.InsertionProbe;

internal sealed class MenuPopupObserver : IDisposable
{
    private const uint EventSystemMenuPopupStart = 0x0006;
    private const uint EventSystemMenuPopupEnd = 0x0007;
    private const uint WineventOutOfContext = 0x0000;
    private readonly WinEventDelegate _callback;
    private readonly IntPtr _hook;
    private int _observed;

    public MenuPopupObserver()
    {
        _callback = OnWinEvent;
        _hook = SetWinEventHook(
            EventSystemMenuPopupStart,
            EventSystemMenuPopupEnd,
            IntPtr.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext);
        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException("Windows system-menu observer could not be installed.");
        }
    }

    public bool Observed => Volatile.Read(ref _observed) != 0;
    public void Reset() => Volatile.Write(ref _observed, 0);

    private void OnWinEvent(
        IntPtr hook,
        uint eventType,
        IntPtr window,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime)
    {
        if (eventType == EventSystemMenuPopupStart)
        {
            Volatile.Write(ref _observed, 1);
        }
    }

    public void Dispose()
    {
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
