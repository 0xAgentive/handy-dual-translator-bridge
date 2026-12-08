using Microsoft.Win32;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed class WindowsStartupRegistration
{
    internal const string ValueName = "HandyDualTranslatorBridge";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _executablePath;

    public WindowsStartupRegistration(string executablePath)
    {
        _executablePath = Path.GetFullPath(executablePath);
    }

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var current = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            return string.Equals(current, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public string Command => Quote(_executablePath);

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                        ?? throw new InvalidOperationException("Не удалось открыть параметры автозапуска Windows.");
        if (enabled)
        {
            key.SetValue(ValueName, Command, RegistryValueKind.String);
            return;
        }

        key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    internal static string Quote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";
}
