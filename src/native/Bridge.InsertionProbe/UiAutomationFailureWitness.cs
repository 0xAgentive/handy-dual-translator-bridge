using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using HandyLocalChromeTranslatorBridge.Acceptance;

namespace HandyLocalChromeTranslatorBridge.InsertionProbe;

internal sealed record UiAutomationFailureWitnessResult(
    string ProcessIdentityHmac,
    string ControlIdentityHmac,
    long ObservedMonotonicMilliseconds,
    int ProcessId);

internal static class UiAutomationFailureWitness
{
    public static async Task<UiAutomationFailureWitnessResult> ObserveAsync(
        string fingerprintKey,
        Stopwatch caseClock,
        CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observed = TryObserve(fingerprintKey, caseClock);
            if (observed is not null)
            {
                return observed;
            }
            await Task.Delay(100, cancellationToken).ConfigureAwait(true);
        }
        throw new TimeoutException("Handy failure overlay/recovery control was not independently observed.");
    }

    private static UiAutomationFailureWitnessResult? TryObserve(
        string fingerprintKey,
        Stopwatch caseClock)
    {
        UiAutomationFailureWitnessResult? result = null;
        _ = EnumWindows((window, _) =>
        {
            if (result is not null || !IsWindowVisible(window) ||
                !string.Equals(WindowTitle(window), AcceptanceUiWitnessPolicy.FailureWindowTitle,
                    StringComparison.Ordinal))
            {
                return true;
            }
            GetWindowThreadProcessId(window, out var rawProcessId);
            if (rawProcessId == 0)
            {
                return true;
            }
            var processId = checked((int)rawProcessId);
            try
            {
                using var process = Process.GetProcessById(processId);
                var root = AutomationElement.FromHandle(window);
                var buttons = root.FindAll(
                        TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                    .Cast<AutomationElement>();
                foreach (var button in buttons)
                {
                    var current = button.Current;
                    var visible = !current.IsOffscreen && IsWindowVisible(window);
                    if (!AcceptanceUiWitnessPolicy.IsAuthoritative(
                            process.ProcessName,
                            AcceptanceUiWitnessPolicy.FailureWindowTitle,
                            "button",
                            visible,
                            current.IsEnabled))
                    {
                        continue;
                    }
                    var processHmac = AcceptanceFingerprint.Compute(
                        fingerprintKey, $"{process.ProcessName.ToLowerInvariant()}|{processId}");
                    var controlIdentity = string.Join('.', button.GetRuntimeId());
                    var controlHmac = AcceptanceFingerprint.Compute(
                        fingerprintKey,
                        $"post-process-recovery|{processId}|{current.ControlType.Id}|{current.ClassName}|" +
                        $"{current.AutomationId}|{controlIdentity}");
                    result = new UiAutomationFailureWitnessResult(
                        processHmac,
                        controlHmac,
                        caseClock.ElapsedMilliseconds,
                        processId);
                    return false;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                       ElementNotAvailableException)
            {
            }
            return true;
        }, nint.Zero);
        return result;
    }

    private static string WindowTitle(nint window)
    {
        var length = GetWindowTextLength(window);
        var buffer = new char[Math.Min(length + 1, 256)];
        var copied = GetWindowText(window, buffer, buffer.Length);
        return copied <= 0 ? string.Empty : new string(buffer, 0, copied);
    }

    private delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, [Out] char[] text, int maximumCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);
}
