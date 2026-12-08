using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using HandyLocalChromeTranslatorBridge.Acceptance;

namespace HandyLocalChromeTranslatorBridge.InsertionProbe;

internal sealed class ExternalTargetObserver : IAsyncDisposable
{
    private const int SwRestore = 9;
    private readonly AutomationElement? _textElement;
    private readonly AcceptanceLocalTextareaHarness? _domHarness;

    private ExternalTargetObserver(
        string targetKind,
        nint windowHandle,
        int processId,
        string processIdentityHmac,
        string controlIdentityHmac,
        string beforeText,
        AutomationElement? textElement,
        AcceptanceLocalTextareaHarness? domHarness)
    {
        TargetKind = targetKind;
        ObserverKind = AcceptanceExternalTarget.ObserverKind(targetKind);
        WindowHandle = windowHandle;
        ProcessId = processId;
        ProcessIdentityHmac = processIdentityHmac;
        ControlIdentityHmac = controlIdentityHmac;
        BeforeText = beforeText;
        _textElement = textElement;
        _domHarness = domHarness;
    }

    public string TargetKind { get; }
    public string ObserverKind { get; }
    public nint WindowHandle { get; }
    public int ProcessId { get; }
    public string ProcessIdentityHmac { get; }
    public string ControlIdentityHmac { get; }
    public string BeforeText { get; }

    public static async Task<ExternalTargetObserver> PrepareAsync(
        string targetKind,
        string fingerprintKey,
        string sessionDirectory,
        CancellationToken cancellationToken)
    {
        if (targetKind == "edge_textarea")
        {
            return await PrepareEdgeAsync(fingerprintKey, cancellationToken).ConfigureAwait(true);
        }

        int? preferredProcessId = targetKind switch
        {
            "notepad" => StartNotepad(),
            "vscode_editor" => StartVisualStudioCode(sessionDirectory),
            "codex_composer" => null,
            _ => throw new InvalidDataException("Unsupported external acceptance target.")
        };
        var window = await WaitForWindowAsync(
            targetKind, preferredProcessId, titleFragment: null, cancellationToken).ConfigureAwait(true);
        ActivateWindow(window);
        var element = await WaitForEditableElementAsync(window, targetKind, cancellationToken).ConfigureAwait(true);
        var before = ReadElementText(element);
        if (before.Length != 0)
        {
            throw new InvalidDataException("External acceptance target must be a new blank field.");
        }
        var processId = ProcessIdForWindow(window);
        var processName = Process.GetProcessById(processId).ProcessName;
        if (!AcceptanceExternalTarget.IsAllowedProcess(targetKind, processName))
        {
            throw new InvalidDataException("External acceptance target process identity changed.");
        }
        var processIdentity = AcceptanceFingerprint.Compute(
            fingerprintKey, $"{processName.ToLowerInvariant()}|{processId}");
        var controlIdentity = AcceptanceFingerprint.Compute(
            fingerprintKey, ControlIdentity(element, processId, targetKind));
        return new ExternalTargetObserver(
            targetKind, window, processId, processIdentity, controlIdentity, before, element, null);
    }

    public AcceptanceTargetReadbackResult Capture(
        string fingerprintKey,
        string? expectedResultHmac,
        int? expectedResultChars,
        bool lateDeltaObserved) =>
        AcceptanceTargetReadback.Analyze(
            fingerprintKey,
            BeforeText,
            ReadCurrentText(),
            expectedResultHmac,
            expectedResultChars,
            lateDeltaObserved);

    private string ReadCurrentText()
    {
        if (_domHarness is not null)
        {
            return _domHarness.ReadValue();
        }
        return ReadElementText(_textElement ??
            throw new InvalidOperationException("External target text element is missing."));
    }

    private static async Task<ExternalTargetObserver> PrepareEdgeAsync(
        string fingerprintKey,
        CancellationToken cancellationToken)
    {
        var harness = await AcceptanceLocalTextareaHarness.StartAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            harness.SetValue(string.Empty);
            var start = new ProcessStartInfo(ResolveEdgePath())
            {
                UseShellExecute = false,
                CreateNoWindow = false
            };
            start.ArgumentList.Add("--new-window");
            start.ArgumentList.Add("--no-first-run");
            start.ArgumentList.Add(harness.PageUri.AbsoluteUri);
            _ = Process.Start(start) ?? throw new InvalidOperationException("Microsoft Edge did not start.");
            var window = await WaitForWindowAsync(
                "edge_textarea", null, "Handy acceptance", cancellationToken).ConfigureAwait(true);
            await WaitUntilAsync(
                () => harness.PageRequestCount > 0,
                TimeSpan.FromSeconds(15),
                cancellationToken).ConfigureAwait(true);
            ActivateWindow(window);
            var processId = ProcessIdForWindow(window);
            using var process = Process.GetProcessById(processId);
            if (!AcceptanceExternalTarget.IsAllowedProcess("edge_textarea", process.ProcessName))
            {
                throw new InvalidDataException("Local textarea opened outside Microsoft Edge.");
            }
            var processIdentity = AcceptanceFingerprint.Compute(
                fingerprintKey, $"{process.ProcessName.ToLowerInvariant()}|{processId}");
            var controlIdentity = AcceptanceFingerprint.Compute(
                fingerprintKey, $"edge-local-dom|{processId}|hdt-target|{harness.PageUri.Authority}");
            return new ExternalTargetObserver(
                "edge_textarea", window, processId, processIdentity, controlIdentity,
                harness.ReadValue(), null, harness);
        }
        catch
        {
            await harness.DisposeAsync().ConfigureAwait(true);
            throw;
        }
    }

    private static int StartNotepad()
    {
        var process = Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true })
                      ?? throw new InvalidOperationException("Windows Notepad did not start.");
        return process.Id;
    }

    private static int StartVisualStudioCode(string sessionDirectory)
    {
        Directory.CreateDirectory(sessionDirectory);
        var targetPath = Path.Combine(sessionDirectory, "vscode-acceptance-target.txt");
        File.WriteAllBytes(targetPath, []);
        var start = new ProcessStartInfo(ResolveVisualStudioCodePath())
        {
            UseShellExecute = false,
            CreateNoWindow = false
        };
        start.ArgumentList.Add("--new-window");
        start.ArgumentList.Add("--disable-extensions");
        start.ArgumentList.Add("--skip-release-notes");
        start.ArgumentList.Add("--skip-welcome");
        start.ArgumentList.Add(targetPath);
        var process = Process.Start(start) ??
                      throw new InvalidOperationException("Visual Studio Code did not start.");
        return process.Id;
    }

    private static string ResolveEdgePath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe")
        };
        return candidates.FirstOrDefault(File.Exists) ??
               throw new FileNotFoundException("Microsoft Edge Stable is required for the local textarea case.");
    }

    private static string ResolveVisualStudioCodePath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft VS Code", "Code.exe")
        };
        return candidates.FirstOrDefault(File.Exists) ??
               throw new FileNotFoundException("Visual Studio Code is required for the external acceptance case.");
    }

    private static async Task<nint> WaitForWindowAsync(
        string targetKind,
        int? preferredProcessId,
        string? titleFragment,
        CancellationToken cancellationToken)
    {
        nint match = nint.Zero;
        await WaitUntilAsync(() =>
        {
            match = FindWindow(targetKind, preferredProcessId, titleFragment);
            return match != nint.Zero;
        }, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(true);
        return match;
    }

    private static nint FindWindow(string targetKind, int? preferredProcessId, string? titleFragment)
    {
        var matches = new List<(nint Window, bool Preferred)>();
        _ = EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window))
            {
                return true;
            }
            var processId = ProcessIdForWindow(window);
            try
            {
                using var process = Process.GetProcessById(processId);
                if (!AcceptanceExternalTarget.IsAllowedProcess(targetKind, process.ProcessName))
                {
                    return true;
                }
                if (titleFragment is not null &&
                    !WindowTitle(window).Contains(titleFragment, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                matches.Add((window, preferredProcessId.HasValue && processId == preferredProcessId.Value));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
            }
            return true;
        }, nint.Zero);
        return matches.OrderByDescending(item => item.Preferred).Select(item => item.Window).FirstOrDefault();
    }

    private static async Task<AutomationElement> WaitForEditableElementAsync(
        nint window,
        string targetKind,
        CancellationToken cancellationToken)
    {
        AutomationElement? match = null;
        await WaitUntilAsync(() =>
        {
            try
            {
                var root = AutomationElement.FromHandle(window);
                var candidates = root.FindAll(TreeScope.Descendants, Condition.TrueCondition)
                    .Cast<AutomationElement>()
                    .Where(IsReadableEditable)
                    .Where(element => ReadElementText(element).Length == 0)
                    .Select(element => new
                    {
                        Element = element,
                        Bounds = element.Current.BoundingRectangle
                    });
                match = targetKind == "codex_composer"
                    ? candidates.OrderByDescending(item => item.Bounds.Bottom)
                        .ThenByDescending(item => item.Bounds.Width * item.Bounds.Height)
                        .Select(item => item.Element).FirstOrDefault()
                    : candidates.OrderByDescending(item => item.Bounds.Width * item.Bounds.Height)
                        .ThenByDescending(item => item.Bounds.Bottom)
                        .Select(item => item.Element).FirstOrDefault();
                if (match is null)
                {
                    return false;
                }
                match.SetFocus();
                return true;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException)
            {
                match = null;
                return false;
            }
        }, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(true);
        return match ?? throw new InvalidOperationException("External editable control disappeared.");
    }

    private static bool IsReadableEditable(AutomationElement element)
    {
        try
        {
            var current = element.Current;
            if (!current.IsEnabled || current.IsOffscreen || !current.IsKeyboardFocusable ||
                current.ControlType is not ({ } type) ||
                (type != ControlType.Edit && type != ControlType.Document))
            {
                return false;
            }
            return element.TryGetCurrentPattern(ValuePattern.Pattern, out _) ||
                   element.TryGetCurrentPattern(TextPattern.Pattern, out _);
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
    }

    private static string ReadElementText(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var valuePattern))
            {
                return ((ValuePattern)valuePattern).Current.Value;
            }
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out var textPattern))
            {
                var value = ((TextPattern)textPattern).DocumentRange.GetText(-1);
                if (value.Length > 1_000_000)
                {
                    throw new InvalidDataException("External target readback exceeded its bound.");
                }
                return value;
            }
        }
        catch (ElementNotAvailableException ex)
        {
            throw new InvalidDataException("External target control is no longer available.", ex);
        }
        throw new InvalidDataException("External target does not expose objective text readback.");
    }

    private static string ControlIdentity(AutomationElement element, int processId, string targetKind)
    {
        var current = element.Current;
        var runtimeId = string.Join('.', element.GetRuntimeId());
        return $"{targetKind}|{processId}|{current.ControlType.Id}|{current.ClassName}|{current.AutomationId}|{runtimeId}";
    }

    private static void ActivateWindow(nint window)
    {
        _ = ShowWindow(window, SwRestore);
        if (!SetForegroundWindow(window))
        {
            throw new InvalidOperationException("Windows did not activate the external acceptance target.");
        }
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (condition())
            {
                return;
            }
            await Task.Delay(100, cancellationToken).ConfigureAwait(true);
        }
        throw new TimeoutException("External acceptance target did not become ready within its bound.");
    }

    private static int ProcessIdForWindow(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var processId);
        return checked((int)processId);
    }

    private static string WindowTitle(nint window)
    {
        var length = GetWindowTextLength(window);
        var buffer = new char[Math.Min(length + 1, 1024)];
        var copied = GetWindowText(window, buffer, buffer.Length);
        return copied <= 0 ? string.Empty : new string(buffer, 0, copied);
    }

    public async ValueTask DisposeAsync()
    {
        if (_domHarness is not null)
        {
            await _domHarness.DisposeAsync().ConfigureAwait(true);
        }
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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, [Out] char[] text, int maximumCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);
}
