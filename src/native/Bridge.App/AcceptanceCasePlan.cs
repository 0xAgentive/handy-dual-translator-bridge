using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed record AcceptanceCasePlan(
    string CaseId,
    string PromptId,
    string Mode,
    string ProviderId,
    string FaultId,
    string? HotkeyCandidate = null,
    string? TargetApplication = "insertion_probe",
    bool UseProbe = true,
    string TargetMode = "multiline",
    int Attempt = 1,
    string ContentLane = "physical_marker",
    string? ExpectedMarker = null)
{
    public int ObservationWindowMs => Mode == "translated_failure" ? 20_000 : 5_000;

    public string? EffectiveMarker => ContentLane == "physical_marker"
        ? ExpectedMarker ?? MarkerForCase(CaseId)
        : null;

    public AcceptanceCasePlan Retry()
    {
        if (Attempt >= 2)
        {
            throw new InvalidOperationException("Acceptance case retry budget is exhausted.");
        }
        return this with { Attempt = Attempt + 1 };
    }

    public static IReadOnlyList<AcceptanceCasePlan> PhysicalCases(string effectiveHotkey)
    {
        var plans = new List<AcceptanceCasePlan>();
        var webPrompts = new[]
        {
            "short.1", "short.2", "short.3", "short.4", "short.5",
            "short.6", "short.7", "short.8", "short.9", "short.10",
            "repeat.1", "repeat.1", "repeat.1",
            "multiline.1", "multiline.2", "multiline.3",
            "numbers.1", "numbers.2", "long.1"
        };
        for (var index = 0; index < webPrompts.Length; index++)
        {
            plans.Add(new AcceptanceCasePlan(
                $"web.physical.{index + 1:D2}",
                webPrompts[index],
                "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId,
                AcceptanceFaultIds.None,
                effectiveHotkey,
                TargetMode: TargetModeFor(webPrompts[index], index)));
        }

        for (var index = 1; index <= 3; index++)
        {
            plans.Add(new AcceptanceCasePlan(
                $"ordinary.{index:D2}",
                $"ordinary.{index}",
                "ordinary",
                "ordinary_handy",
                AcceptanceFaultIds.None,
                TargetMode: index == 1 ? "single_line" : index == 2 ? "multiline" : "rich_text"));
        }

        for (var index = 1; index <= 3; index++)
        {
            plans.Add(new AcceptanceCasePlan(
                $"local.physical.{index:D2}",
                $"local.{index}",
                "translated_success",
                BridgeConstants.ChromiumLocalProviderId,
                AcceptanceFaultIds.None,
                effectiveHotkey,
                TargetMode: index == 1 ? "single_line" : index == 2 ? "multiline" : "rich_text"));
        }

        foreach (var (faultId, providerId) in new[]
                 {
                     (AcceptanceFaultIds.WebDisabled, BridgeConstants.GoogleTranslateWebProviderId),
                     (AcceptanceFaultIds.WebTimeout, BridgeConstants.GoogleTranslateWebProviderId),
                     (AcceptanceFaultIds.WebEmptyResult, BridgeConstants.GoogleTranslateWebProviderId),
                     (AcceptanceFaultIds.LocalUnavailable, BridgeConstants.ChromiumLocalProviderId),
                     (AcceptanceFaultIds.NativeDisconnect, BridgeConstants.ChromiumLocalProviderId),
                     (AcceptanceFaultIds.CancelThenLateResult, BridgeConstants.GoogleTranslateWebProviderId)
                 })
        {
            plans.Add(new AcceptanceCasePlan(
                $"fault.{faultId["accept.".Length..]}",
                "fault.1",
                "translated_failure",
                providerId,
                faultId,
                effectiveHotkey,
                TargetMode: "multiline"));
        }

        plans.Add(new AcceptanceCasePlan(
            "hotkey.long-hold",
            "short.2",
            "translated_success",
            BridgeConstants.GoogleTranslateWebProviderId,
            AcceptanceFaultIds.None,
            effectiveHotkey));

        for (var index = 1; index <= 3; index++)
        {
            plans.Add(new AcceptanceCasePlan(
                $"repeat.identical.{index:D2}",
                "repeat.1",
                "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId,
                AcceptanceFaultIds.None,
                effectiveHotkey,
                ExpectedMarker: "синий маяк повтор"));
        }

        plans.AddRange([
            new AcceptanceCasePlan(
                "external.notepad", "short.3", "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId, AcceptanceFaultIds.None, effectiveHotkey,
                TargetApplication: "notepad", TargetMode: "single_line"),
            new AcceptanceCasePlan(
                "external.edge-textarea", "short.4", "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId, AcceptanceFaultIds.None, effectiveHotkey,
                TargetApplication: "edge_textarea", TargetMode: "multiline"),
            new AcceptanceCasePlan(
                "external.codex-composer", "short.5", "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId, AcceptanceFaultIds.None, effectiveHotkey,
                TargetApplication: "codex_composer", TargetMode: "multiline"),
            new AcceptanceCasePlan(
                "external.vscode-editor", "multiline.3", "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId, AcceptanceFaultIds.None, effectiveHotkey,
                TargetApplication: "vscode_editor", TargetMode: "multiline")
        ]);
        return plans;
    }

    public static string MarkerForCase(string caseId)
    {
        if (caseId.StartsWith("repeat.identical.", StringComparison.Ordinal))
        {
            return "синий маяк повтор";
        }
        if (caseId.StartsWith("web.physical.", StringComparison.Ordinal))
        {
            return $"синий маяк веб {NumericSuffix(caseId)}";
        }
        if (caseId.StartsWith("ordinary.", StringComparison.Ordinal))
        {
            return $"синий маяк обычный {NumericSuffix(caseId)}";
        }
        if (caseId.StartsWith("local.physical.", StringComparison.Ordinal))
        {
            return $"синий маяк локальный {NumericSuffix(caseId)}";
        }
        if (caseId.StartsWith("hotkey.candidate.", StringComparison.Ordinal))
        {
            return $"синий маяк клавиша {NumericSuffix(caseId)}";
        }
        return caseId switch
        {
            "hotkey.long-hold" => "синий маяк удержание",
            "external.notepad" => "синий маяк блокнот",
            "external.edge-textarea" => "синий маяк браузер",
            "external.codex-composer" => "синий маяк кодекс",
            "external.vscode-editor" => "синий маяк редактор",
            "fault.web-disabled" => "синий маяк веб отключен",
            "fault.web-timeout" => "синий маяк веб ожидание",
            "fault.web-empty-result" => "синий маяк веб пусто",
            "fault.local-unavailable" => "синий маяк локально недоступно",
            "fault.native-disconnect" => "синий маяк соединение",
            "fault.cancel-then-late-result" => "синий маяк отмена",
            _ => "синий маяк проверка"
        };
    }

    private static string NumericSuffix(string caseId)
    {
        var value = caseId[(caseId.LastIndexOf('.') + 1)..].TrimStart('0');
        return value.Length == 0 ? "0" : value;
    }

    private static string TargetModeFor(string promptId, int index) =>
        promptId.StartsWith("multiline.", StringComparison.Ordinal)
            ? index % 2 == 0 ? "multiline" : "rich_text"
            : (index % 3) switch
            {
                0 => "single_line",
                1 => "multiline",
                _ => "rich_text"
            };
}
