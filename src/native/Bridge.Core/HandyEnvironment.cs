using System.Text.Json;
using System.Text.Json.Nodes;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record HandyBaseline(
    string? Version,
    string? InstallPath,
    string? AppDataPath,
    string? ConfigPath,
    string? LogPath,
    string? TranscribeHotkey,
    string? PostProcessHotkey,
    string? SelectedModel,
    string? SelectedMicrophone,
    string? PasteMethod,
    bool? PostProcessEnabled,
    bool? ExperimentalEnabled);

public static class HandyEnvironment
{
    public static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.pais.handy", "settings_store.json");

    public static HandyBaseline Detect()
    {
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.pais.handy");
        var localData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.pais.handy");
        var logPath = Path.Combine(localData, "logs", "handy.log");
        var installPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Handy");
        string? version = null;
        var exe = Path.Combine(installPath, "handy.exe");
        if (File.Exists(exe))
        {
            version = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        }

        string? transcribeHotkey = null;
        string? postProcessHotkey = null;
        string? selectedModel = null;
        string? selectedMicrophone = null;
        string? pasteMethod = null;
        bool? postProcessEnabled = null;
        bool? experimentalEnabled = null;

        if (File.Exists(SettingsPath))
        {
            var root = JsonNode.Parse(File.ReadAllText(SettingsPath))?["settings"] as JsonObject;
            transcribeHotkey = root?["bindings"]?["transcribe"]?["current_binding"]?.GetValue<string>();
            postProcessHotkey = root?["bindings"]?["transcribe_with_post_process"]?["current_binding"]?.GetValue<string>();
            selectedModel = root?["selected_model"]?.GetValue<string>();
            selectedMicrophone = root?["selected_microphone"]?.GetValue<string>();
            pasteMethod = root?["paste_method"]?.GetValue<string>();
            postProcessEnabled = root?["post_process_enabled"]?.GetValue<bool>();
            experimentalEnabled = root?["experimental_enabled"]?.GetValue<bool>();
        }

        return new HandyBaseline(
            version,
            Directory.Exists(installPath) ? installPath : null,
            Directory.Exists(appData) ? appData : null,
            File.Exists(SettingsPath) ? SettingsPath : null,
            File.Exists(logPath) ? logPath : null,
            transcribeHotkey,
            postProcessHotkey,
            selectedModel,
            selectedMicrophone,
            pasteMethod,
            postProcessEnabled,
            experimentalEnabled);
    }
}
