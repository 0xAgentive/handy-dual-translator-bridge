namespace HandyLocalChromeTranslatorBridge.Acceptance;

public static class OwnerEvidenceRoles
{
    public const string CandidateFreeze = "candidate_freeze";
    public const string StaticValidation = "static_validation";
    public const string WebValidation = "web_validation";
    public const string LocalValidation = "local_validation";
    public const string PhysicalAcceptanceReport = "physical_acceptance_report";
    public const string PhysicalRunRecords = "physical_run_records";
    public const string DeterministicContent = "deterministic_content";
    public const string RollbackRestore = "rollback_restore";
    public const string OwnerApproval = "owner_approval";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        CandidateFreeze,
        StaticValidation,
        WebValidation,
        LocalValidation,
        PhysicalAcceptanceReport,
        PhysicalRunRecords,
        DeterministicContent,
        RollbackRestore,
        OwnerApproval
    };
}

public sealed record OwnerP0GateDefinition(
    string Id,
    string SemanticCheckId,
    string SemanticCheckVersion,
    string Description,
    IReadOnlyList<string> RequiredRoles);

public static class OwnerP0GateDefinitions
{
    public const string SemanticVersion = "3.0";

    public static IReadOnlyList<OwnerP0GateDefinition> All { get; } = Build();

    private static IReadOnlyList<OwnerP0GateDefinition> Build()
    {
        var descriptions = new[]
        {
            "Exact rc.1 donor commit/tree is an ancestor of the clean candidate branch.",
            "Candidate is 0.5.0-rc.2 or later and its tag/version identity is exact.",
            "All required production artifacts and configuration are frozen before live evidence.",
            "Setup, Portable and patched Handy bytes on the Windows target match the freeze.",
            "Per-user install, repair and uninstall lifecycle completed from exact frozen bytes.",
            "Installed component inventory recomputes and matches the candidate freeze.",
            "Google Web remains the isolated native Edge consumer-DOM route without main-profile state.",
            "Freeze-bound Google representative, Unicode and protected suites pass.",
            "Freeze-bound cancellation and timeout suites pass without late terminal/insertion.",
            "Chromium Local passes independently and does not affect Google readiness.",
            "Automatic provider fallback is disabled across static and live evidence.",
            "Loopback endpoint is authenticated and rejects remote or unauthenticated access.",
            "Native Messaging and pipe scopes are current-user only and extension identity is exact.",
            "Security scan excludes forbidden Google endpoints, profile access, broad permissions and evasion.",
            "Logs and acceptance evidence contain no plaintext content, audio, clipboard, titles or secrets.",
            "Original ordinary Handy binding is recovered from and matches the protected baseline.",
            "An approved physical translated shortcut is registered and starts translated mode.",
            "Only the actual global shortcut callback can satisfy physical trigger authority.",
            "No Windows system menu or competing shortcut action is observed.",
            "Long-hold/repeat evidence contains exactly one callback, recording and request.",
            "Every physical success has a selected microphone HMAC and captured samples.",
            "Every physical success has positive audio duration and no zero-sample capture.",
            "Case IDs are bound to physical marker or deterministic fixture evidence.",
            "Translated ASR HMAC equals the Bridge source HMAC.",
            "Bridge result HMAC equals Handy terminal and pre-paste HMACs.",
            "Objective target delta HMAC equals the Bridge result HMAC.",
            "Exactly one recording, request, terminal, paste and logical insertion occur.",
            "Foreground target stays unchanged and Edge never activates during translation.",
            "Notepad translated insertion passes with objective readback.",
            "Edge local textarea translated insertion passes with objective DOM readback.",
            "Codex or ChatGPT composer translated insertion passes with objective evidence.",
            "Visual Studio Code multiline insertion passes with objective evidence.",
            "Boundary whitespace, blank lines, multiline text, ZWJ and ZWNJ are preserved.",
            "Repeated identical physical dictations use fresh generations and insert once each.",
            "Web-disabled failure has zero insertion plus independently observed UI recovery.",
            "Timeout/cancel-late failures have zero insertion through the late window.",
            "Local-unavailable/native-disconnect failures insert nothing and never fallback.",
            "Notification and recovery controls are independently observed in Handy UI.",
            "Full original rollback and exact candidate final restore are executed and smoke-tested.",
            "All gates are derived from hash-bound evidence and owner approval binds exact risks/artifacts."
        };
        var roles = new[]
        {
            R(OwnerEvidenceRoles.CandidateFreeze, OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.CandidateFreeze),
            R(OwnerEvidenceRoles.CandidateFreeze, OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.CandidateFreeze, OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.CandidateFreeze, OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.StaticValidation, OwnerEvidenceRoles.WebValidation),
            R(OwnerEvidenceRoles.WebValidation),
            R(OwnerEvidenceRoles.WebValidation),
            R(OwnerEvidenceRoles.LocalValidation),
            R(OwnerEvidenceRoles.StaticValidation, OwnerEvidenceRoles.WebValidation,
                OwnerEvidenceRoles.LocalValidation, OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.StaticValidation),
            R(OwnerEvidenceRoles.StaticValidation, OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.StaticValidation, OwnerEvidenceRoles.RollbackRestore),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords, OwnerEvidenceRoles.DeterministicContent),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords, OwnerEvidenceRoles.DeterministicContent),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.PhysicalRunRecords),
            R(OwnerEvidenceRoles.RollbackRestore),
            R(OwnerEvidenceRoles.OwnerApproval)
        };
        return Enumerable.Range(1, 40).Select(index => new OwnerP0GateDefinition(
            $"P0-{index:D2}", $"check.p0-{index:D2}", SemanticVersion,
            descriptions[index - 1], roles[index - 1])).ToArray();
    }

    private static string[] R(params string[] roles) => roles;
}
