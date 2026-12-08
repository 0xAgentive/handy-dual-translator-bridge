namespace HandyLocalChromeTranslatorBridge.Acceptance;

public static class AcceptanceExternalTarget
{
    public static string ObserverKind(string targetKind) => targetKind switch
    {
        "insertion_probe" => "probe_delta",
        "edge_textarea" => "local_dom_harness",
        "notepad" or "codex_composer" or "vscode_editor" => "uia_text",
        _ => throw new InvalidDataException("Unknown acceptance target kind.")
    };

    public static bool IsAllowedProcess(string targetKind, string processName)
    {
        var normalized = Path.GetFileNameWithoutExtension(processName).ToLowerInvariant();
        return targetKind switch
        {
            "insertion_probe" => normalized == "handydualtranslatorinsertionprobe",
            "notepad" => normalized == "notepad",
            "edge_textarea" => normalized == "msedge",
            "codex_composer" => normalized is "codex" or "chatgpt",
            "vscode_editor" => normalized == "code",
            _ => false
        };
    }
}
