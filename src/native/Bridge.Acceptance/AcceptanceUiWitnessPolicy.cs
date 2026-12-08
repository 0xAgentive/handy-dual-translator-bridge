namespace HandyLocalChromeTranslatorBridge.Acceptance;

public static class AcceptanceUiWitnessPolicy
{
    public const string FailureWindowTitle = "Handy - translation blocked - recovery available";

    public static bool IsAuthoritative(
        string processName,
        string windowTitle,
        string controlType,
        bool visible,
        bool enabled) =>
        string.Equals(Path.GetFileNameWithoutExtension(processName), "handy", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(windowTitle, FailureWindowTitle, StringComparison.Ordinal) &&
        string.Equals(controlType, "button", StringComparison.OrdinalIgnoreCase) &&
        visible && enabled;
}
