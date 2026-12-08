using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Core;

public static class ReadinessGateState
{
    public const string Pass = "pass";
    public const string Fail = "fail";
    public const string NotEvaluated = "not_evaluated";

    public static bool IsValid(string value) => value is Pass or Fail or NotEvaluated;
}

public static class P0GateState
{
    public const string Pass = "pass";
    public const string Fail = "fail";
    public const string NotEvaluated = "not_evaluated";
    public const string NotApplicable = "not_applicable";

    public static bool IsValid(string value) =>
        value is Pass or Fail or NotEvaluated or NotApplicable;
}

public sealed record ProductReadinessSnapshot
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = 2;

    [JsonPropertyName("acceptance_session_id")]
    public Guid? AcceptanceSessionId { get; init; }

    [JsonPropertyName("acceptance_report_sha256")]
    public string? AcceptanceReportSha256 { get; init; }

    [JsonPropertyName("ledger_id")]
    public string? LedgerId { get; init; }

    [JsonPropertyName("ledger_entry_sha256")]
    public string? LedgerEntrySha256 { get; init; }

    [JsonPropertyName("handy_detected")]
    public string HandyDetected { get; init; } = ReadinessGateState.NotEvaluated;

    [JsonPropertyName("handy_configured")]
    public string HandyConfigured { get; init; } = ReadinessGateState.NotEvaluated;

    [JsonPropertyName("translated_hotkey_configured")]
    public string TranslatedHotkeyConfigured { get; init; } = ReadinessGateState.NotEvaluated;

    [JsonPropertyName("translated_hotkey_tested")]
    public string TranslatedHotkeyTested { get; init; } = ReadinessGateState.NotEvaluated;

    [JsonPropertyName("fail_closed_proven")]
    public string FailClosedProven { get; init; } = ReadinessGateState.NotEvaluated;

    [JsonPropertyName("last_end_to_end_smoke")]
    public string LastEndToEndSmoke { get; init; } = ReadinessGateState.NotEvaluated;

    [JsonPropertyName("handy_settings_sha256")]
    public string? HandySettingsSha256 { get; init; }

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset? UpdatedAtUtc { get; init; }

    [JsonIgnore]
    public string TranslatedHotkeyGate => Combine(TranslatedHotkeyConfigured, TranslatedHotkeyTested);

    [JsonIgnore]
    public bool RequiredUserFlowGatesPass =>
        HasValidatedAcceptanceAuthority &&
        HandyDetected == ReadinessGateState.Pass &&
        HandyConfigured == ReadinessGateState.Pass &&
        TranslatedHotkeyGate == ReadinessGateState.Pass &&
        FailClosedProven == ReadinessGateState.Pass &&
        LastEndToEndSmoke == ReadinessGateState.Pass;

    public void Validate()
    {
        var authorityFields = new object?[]
        {
            AcceptanceSessionId,
            AcceptanceReportSha256,
            LedgerId,
            LedgerEntrySha256
        };
        var authorityFieldCount = authorityFields.Count(value => value is not null);
        var hasPassGate = new[]
        {
            HandyDetected,
            HandyConfigured,
            TranslatedHotkeyConfigured,
            TranslatedHotkeyTested,
            FailClosedProven,
            LastEndToEndSmoke
        }.Contains(ReadinessGateState.Pass, StringComparer.Ordinal);
        if (SchemaVersion != 2 ||
            !ReadinessGateState.IsValid(HandyDetected) ||
            !ReadinessGateState.IsValid(HandyConfigured) ||
            !ReadinessGateState.IsValid(TranslatedHotkeyConfigured) ||
            !ReadinessGateState.IsValid(TranslatedHotkeyTested) ||
            !ReadinessGateState.IsValid(FailClosedProven) ||
            !ReadinessGateState.IsValid(LastEndToEndSmoke) ||
            (HandySettingsSha256 is not null && !IsSha256(HandySettingsSha256)) ||
            authorityFieldCount is not (0 or 4) ||
            (AcceptanceSessionId is Guid sessionId && sessionId == Guid.Empty) ||
            (AcceptanceReportSha256 is not null && !IsSha256(AcceptanceReportSha256)) ||
            (LedgerEntrySha256 is not null && !IsSha256(LedgerEntrySha256)) ||
            (LedgerId is not null && !IsLedgerId(LedgerId)) ||
            (hasPassGate && authorityFieldCount != 4))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Product readiness evidence is invalid.");
        }
    }

    [JsonIgnore]
    public bool HasValidatedAcceptanceAuthority =>
        AcceptanceSessionId is not null &&
        AcceptanceReportSha256 is not null &&
        LedgerId is not null &&
        LedgerEntrySha256 is not null;

    private static string Combine(string configured, string tested)
    {
        if (configured == ReadinessGateState.Fail || tested == ReadinessGateState.Fail)
        {
            return ReadinessGateState.Fail;
        }
        return configured == ReadinessGateState.Pass && tested == ReadinessGateState.Pass
            ? ReadinessGateState.Pass
            : ReadinessGateState.NotEvaluated;
    }

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(character => char.IsAsciiHexDigit(character) && !char.IsUpper(character));

    private static bool IsLedgerId(string value) =>
        value.Length is >= 3 and <= 128 &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
}

public sealed record ProductReadinessGateSet
{
    [JsonPropertyName("handy_detected")]
    public required string HandyDetected { get; init; }

    [JsonPropertyName("handy_configured")]
    public required string HandyConfigured { get; init; }

    [JsonPropertyName("translated_hotkey_configured")]
    public required string TranslatedHotkeyConfigured { get; init; }

    [JsonPropertyName("translated_hotkey_tested")]
    public required string TranslatedHotkeyTested { get; init; }

    [JsonPropertyName("fail_closed_proven")]
    public required string FailClosedProven { get; init; }

    [JsonPropertyName("last_end_to_end_smoke")]
    public required string LastEndToEndSmoke { get; init; }

    [JsonIgnore]
    public bool AllPass =>
        HandyDetected == ReadinessGateState.Pass &&
        HandyConfigured == ReadinessGateState.Pass &&
        TranslatedHotkeyConfigured == ReadinessGateState.Pass &&
        TranslatedHotkeyTested == ReadinessGateState.Pass &&
        FailClosedProven == ReadinessGateState.Pass &&
        LastEndToEndSmoke == ReadinessGateState.Pass;

    public void Validate()
    {
        if (!ReadinessGateState.IsValid(HandyDetected) ||
            !ReadinessGateState.IsValid(HandyConfigured) ||
            !ReadinessGateState.IsValid(TranslatedHotkeyConfigured) ||
            !ReadinessGateState.IsValid(TranslatedHotkeyTested) ||
            !ReadinessGateState.IsValid(FailClosedProven) ||
            !ReadinessGateState.IsValid(LastEndToEndSmoke))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance report gates are invalid.");
        }
    }
}

public sealed record ProductReadinessAcceptanceReport
{
    [JsonPropertyName("schema_version")]
    public required string SchemaVersion { get; init; }

    [JsonPropertyName("session_id")]
    public required Guid SessionId { get; init; }

    [JsonPropertyName("ledger_id")]
    public required string LedgerId { get; init; }

    [JsonPropertyName("candidate_version")]
    public required string CandidateVersion { get; init; }

    [JsonPropertyName("candidate_freeze_sha256")]
    public required string CandidateFreezeSha256 { get; init; }

    [JsonPropertyName("operator_id")]
    public required string OperatorId { get; init; }

    [JsonPropertyName("report_status")]
    public required string ReportStatus { get; init; }

    [JsonPropertyName("run_record_count")]
    public required int RunRecordCount { get; init; }

    [JsonPropertyName("critical_failure_count")]
    public required int CriticalFailureCount { get; init; }

    [JsonPropertyName("run_records_sha256")]
    public required string RunRecordsSha256 { get; init; }

    [JsonPropertyName("handy_settings_sha256")]
    public required string HandySettingsSha256 { get; init; }

    [JsonPropertyName("completed_at_utc")]
    public required DateTimeOffset CompletedAtUtc { get; init; }

    [JsonPropertyName("p0_total")]
    public required int P0Total { get; init; }

    [JsonPropertyName("p0_pass")]
    public required int P0Pass { get; init; }

    [JsonPropertyName("p0_fail")]
    public required int P0Fail { get; init; }

    [JsonPropertyName("p0_not_evaluated")]
    public required int P0NotEvaluated { get; init; }

    [JsonPropertyName("p0_not_applicable")]
    public required int P0NotApplicable { get; init; }

    [JsonPropertyName("p0_gates")]
    public required IReadOnlyList<ProductReadinessP0Gate> P0Gates { get; init; }

    [JsonPropertyName("derived_readiness")]
    public required ProductReadinessGateSet DerivedReadiness { get; init; }

    public void Validate()
    {
        DerivedReadiness.Validate();
        foreach (var gate in P0Gates)
        {
            gate.Validate();
        }
        var expectedIds = Enumerable.Range(1, 40).Select(value => $"P0-{value:D2}").ToArray();
        var actualIds = P0Gates.Select(gate => gate.Id).Order(StringComparer.Ordinal).ToArray();
        if (SchemaVersion != "3.0" || SessionId == Guid.Empty ||
            CandidateVersion != BridgeConstants.ProductVersion ||
            !ProductReadinessSnapshotHash.IsSha256(CandidateFreezeSha256) ||
            OperatorId != "owner-local-operator" ||
            ReportStatus is not ("pass" or "fail") ||
            RunRecordCount < 1 || CriticalFailureCount < 0 ||
            !ProductReadinessSnapshotHash.IsSha256(RunRecordsSha256) ||
            !ProductReadinessSnapshotHash.IsSha256(HandySettingsSha256) ||
            !ProductReadinessSnapshotHash.IsLedgerId(LedgerId) ||
            P0Total != 40 || P0Gates.Count != 40 || !actualIds.SequenceEqual(expectedIds) ||
            P0Pass != P0Gates.Count(gate => gate.Status == P0GateState.Pass) ||
            P0Fail != P0Gates.Count(gate => gate.Status == P0GateState.Fail) ||
            P0NotEvaluated != P0Gates.Count(gate => gate.Status == P0GateState.NotEvaluated) ||
            P0NotApplicable != P0Gates.Count(gate => gate.Status == P0GateState.NotApplicable) ||
            P0Pass + P0Fail + P0NotEvaluated + P0NotApplicable != 40 ||
            (ReportStatus == "pass" && (CriticalFailureCount != 0 || P0Pass != 40 ||
                                         P0Fail != 0 || P0NotEvaluated != 0 || P0NotApplicable != 0)) ||
            (ReportStatus == "fail" && CriticalFailureCount == 0 && P0Pass == 40))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance report is invalid.");
        }
    }
}

public sealed record ProductReadinessP0Gate
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("status")]
    public required string Status { get; init; }

    [JsonPropertyName("evidence_locators")]
    public required IReadOnlyList<string> EvidenceLocators { get; init; }

    [JsonPropertyName("artifact_identities")]
    public required IReadOnlyList<string> ArtifactIdentities { get; init; }

    [JsonPropertyName("case_ids")]
    public required IReadOnlyList<string> CaseIds { get; init; }

    [JsonPropertyName("run_ids")]
    public required IReadOnlyList<Guid> RunIds { get; init; }

    [JsonPropertyName("reason")]
    public required string Reason { get; init; }

    public void Validate()
    {
        if (Id.Length != 5 || !Id.StartsWith("P0-", StringComparison.Ordinal) ||
            !int.TryParse(Id.AsSpan(3), out var number) || number is < 1 or > 40 ||
            !P0GateState.IsValid(Status) || string.IsNullOrWhiteSpace(Reason) || Reason.Length > 512 ||
            EvidenceLocators.Count != EvidenceLocators.Distinct(StringComparer.Ordinal).Count() ||
            ArtifactIdentities.Count != ArtifactIdentities.Distinct(StringComparer.Ordinal).Count() ||
            ArtifactIdentities.Any(value => !ProductReadinessSnapshotHash.IsSha256(value)) ||
            CaseIds.Count != CaseIds.Distinct(StringComparer.Ordinal).Count() ||
            RunIds.Count != RunIds.Distinct().Count() || RunIds.Any(value => value == Guid.Empty) ||
            (Status == P0GateState.Pass && (EvidenceLocators.Count == 0 || ArtifactIdentities.Count == 0)))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance P0 gate is invalid.");
        }
    }
}

public sealed record ProductReadinessLedgerEntry
{
    [JsonPropertyName("schema_version")]
    public required string SchemaVersion { get; init; }

    [JsonPropertyName("ledger_id")]
    public required string LedgerId { get; init; }

    [JsonPropertyName("session_id")]
    public required Guid SessionId { get; init; }

    [JsonPropertyName("acceptance_report_sha256")]
    public required string AcceptanceReportSha256 { get; init; }

    [JsonPropertyName("previous_entry_sha256")]
    public string? PreviousEntrySha256 { get; init; }

    [JsonPropertyName("recorded_at_utc")]
    public required DateTimeOffset RecordedAtUtc { get; init; }

    public void Validate()
    {
        if (SchemaVersion != "2.0" || SessionId == Guid.Empty ||
            !ProductReadinessSnapshotHash.IsLedgerId(LedgerId) ||
            !ProductReadinessSnapshotHash.IsSha256(AcceptanceReportSha256) ||
            (PreviousEntrySha256 is not null && !ProductReadinessSnapshotHash.IsSha256(PreviousEntrySha256)))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance ledger entry is invalid.");
        }
    }
}

internal static class ProductReadinessSnapshotHash
{
    public static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(character => char.IsAsciiHexDigit(character) && !char.IsUpper(character));

    public static bool IsLedgerId(string? value) =>
        value is { Length: >= 3 and <= 128 } &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
}

public interface IProductReadinessSource
{
    ProductReadinessSnapshot Snapshot { get; }
}

public sealed class ProductReadinessTracker : IProductReadinessSource
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly object _sync = new();
    private readonly string _path;
    private ProductReadinessSnapshot _snapshot;

    public ProductReadinessTracker(string path)
    {
        _path = Path.GetFullPath(path);
        try
        {
            _snapshot = Load(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or BridgeException)
        {
            _snapshot = new ProductReadinessSnapshot();
            LoadErrorCode = "CONFIGURATION_INVALID";
        }
    }

    public string? LoadErrorCode { get; private set; }

    public ProductReadinessSnapshot Snapshot
    {
        get
        {
            lock (_sync)
            {
                return _snapshot;
            }
        }
    }

    public void RecordHandyAnalysis(bool detected, string? observedSettingsSha256 = null)
    {
        var normalizedObservedHash = observedSettingsSha256?.ToLowerInvariant();
        Update(current =>
        {
            var sameAcceptedBytes = detected && current.HasValidatedAcceptanceAuthority &&
                                    normalizedObservedHash is not null &&
                                    string.Equals(normalizedObservedHash, current.HandySettingsSha256, StringComparison.Ordinal);
            return current with
            {
                HandyDetected = sameAcceptedBytes
                    ? current.HandyDetected
                    : detected ? ReadinessGateState.NotEvaluated : ReadinessGateState.Fail,
                HandyConfigured = sameAcceptedBytes ? current.HandyConfigured : ReadinessGateState.NotEvaluated,
                TranslatedHotkeyConfigured = sameAcceptedBytes ? current.TranslatedHotkeyConfigured : ReadinessGateState.NotEvaluated,
                TranslatedHotkeyTested = sameAcceptedBytes ? current.TranslatedHotkeyTested : ReadinessGateState.NotEvaluated,
                FailClosedProven = sameAcceptedBytes ? current.FailClosedProven : ReadinessGateState.NotEvaluated,
                LastEndToEndSmoke = sameAcceptedBytes ? current.LastEndToEndSmoke : ReadinessGateState.NotEvaluated,
                HandySettingsSha256 = sameAcceptedBytes ? current.HandySettingsSha256 : normalizedObservedHash,
                AcceptanceSessionId = sameAcceptedBytes ? current.AcceptanceSessionId : null,
                AcceptanceReportSha256 = sameAcceptedBytes ? current.AcceptanceReportSha256 : null,
                LedgerId = sameAcceptedBytes ? current.LedgerId : null,
                LedgerEntrySha256 = sameAcceptedBytes ? current.LedgerEntrySha256 : null
            };
        });
    }

    public void RecordHandyConfiguration(string settingsSha256, bool translatedHotkeyConfigured)
    {
        Update(current => current with
        {
            HandyDetected = ReadinessGateState.NotEvaluated,
            HandyConfigured = ReadinessGateState.NotEvaluated,
            TranslatedHotkeyConfigured = ReadinessGateState.NotEvaluated,
            TranslatedHotkeyTested = ReadinessGateState.NotEvaluated,
            FailClosedProven = ReadinessGateState.NotEvaluated,
            LastEndToEndSmoke = ReadinessGateState.NotEvaluated,
            HandySettingsSha256 = settingsSha256.ToLowerInvariant(),
            AcceptanceSessionId = null,
            AcceptanceReportSha256 = null,
            LedgerId = null,
            LedgerEntrySha256 = null
        });
    }

    public void RecordRestore()
    {
        Update(current => current with
        {
            HandyDetected = ReadinessGateState.NotEvaluated,
            HandyConfigured = ReadinessGateState.NotEvaluated,
            TranslatedHotkeyConfigured = ReadinessGateState.NotEvaluated,
            TranslatedHotkeyTested = ReadinessGateState.NotEvaluated,
            FailClosedProven = ReadinessGateState.NotEvaluated,
            LastEndToEndSmoke = ReadinessGateState.NotEvaluated,
            HandySettingsSha256 = null,
            AcceptanceSessionId = null,
            AcceptanceReportSha256 = null,
            LedgerId = null,
            LedgerEntrySha256 = null
        });
    }

    public void RecordValidatedAcceptanceReport(string reportPath, string ledgerEntryPath)
    {
        var reportBytes = File.ReadAllBytes(Path.GetFullPath(reportPath));
        var ledgerBytes = File.ReadAllBytes(Path.GetFullPath(ledgerEntryPath));
        ProductReadinessAcceptanceReport report;
        ProductReadinessLedgerEntry ledger;
        try
        {
            var reportJson = StrictUtf8.GetString(reportBytes);
            var ledgerJson = StrictUtf8.GetString(ledgerBytes);
            StrictJson.RejectDuplicateFields(reportJson, "acceptance report");
            StrictJson.RejectDuplicateFields(ledgerJson, "acceptance ledger entry");
            report = JsonSerializer.Deserialize<ProductReadinessAcceptanceReport>(reportJson, JsonOptions)
                     ?? throw new BridgeException("CONFIGURATION_INVALID", "Acceptance report is empty.");
            ledger = JsonSerializer.Deserialize<ProductReadinessLedgerEntry>(ledgerJson, JsonOptions)
                     ?? throw new BridgeException("CONFIGURATION_INVALID", "Acceptance ledger entry is empty.");
        }
        catch (DecoderFallbackException ex)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance authority is not strict UTF-8.", ex);
        }

        report.Validate();
        ledger.Validate();
        if (report.ReportStatus != "pass" || report.P0Pass != 40 ||
            report.P0Fail != 0 || report.P0NotEvaluated != 0 || report.P0NotApplicable != 0)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Only an exact 40/40 PASS report can become readiness authority.");
        }
        var reportHash = Sha256(reportBytes);
        var ledgerHash = Sha256(ledgerBytes);
        if (ledger.SessionId != report.SessionId || ledger.LedgerId != report.LedgerId ||
            ledger.AcceptanceReportSha256 != reportHash)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance report and ledger entry are not bound.");
        }

        Update(current => new ProductReadinessSnapshot
        {
            AcceptanceSessionId = report.SessionId,
            AcceptanceReportSha256 = reportHash,
            LedgerId = report.LedgerId,
            LedgerEntrySha256 = ledgerHash,
            HandyDetected = report.DerivedReadiness.HandyDetected,
            HandyConfigured = report.DerivedReadiness.HandyConfigured,
            TranslatedHotkeyConfigured = report.DerivedReadiness.TranslatedHotkeyConfigured,
            TranslatedHotkeyTested = report.DerivedReadiness.TranslatedHotkeyTested,
            FailClosedProven = report.DerivedReadiness.FailClosedProven,
            LastEndToEndSmoke = report.DerivedReadiness.LastEndToEndSmoke,
            HandySettingsSha256 = report.HandySettingsSha256,
            UpdatedAtUtc = current.UpdatedAtUtc
        });
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private void Update(Func<ProductReadinessSnapshot, ProductReadinessSnapshot> update)
    {
        lock (_sync)
        {
            var next = update(_snapshot) with { UpdatedAtUtc = DateTimeOffset.UtcNow };
            next.Validate();
            try
            {
                SaveAtomic(_path, next);
                _snapshot = next;
                LoadErrorCode = null;
            }
            catch
            {
                _snapshot = new ProductReadinessSnapshot();
                LoadErrorCode = "CONFIGURATION_INVALID";
                throw;
            }
        }
    }

    private static ProductReadinessSnapshot Load(string path)
    {
        if (!File.Exists(path))
        {
            return new ProductReadinessSnapshot();
        }

        var json = File.ReadAllText(path);
        StrictJson.RejectDuplicateFields(json, "product readiness");
        var snapshot = JsonSerializer.Deserialize<ProductReadinessSnapshot>(json, JsonOptions)
                       ?? throw new BridgeException("CONFIGURATION_INVALID", "Product readiness evidence is empty.");
        snapshot.Validate();
        return snapshot;
    }

    internal static void SaveAtomic<T>(string path, T value)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new BridgeException("CONFIGURATION_INVALID", "State path has no directory.");
        Directory.CreateDirectory(directory);
        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(value, JsonOptions));
            RestrictToCurrentUser(tempPath);
            if (File.Exists(fullPath))
            {
                File.Replace(tempPath, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
            RestrictToCurrentUser(fullPath);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    internal static void RestrictToCurrentUser(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var user = identity.User ?? throw new BridgeException("CONFIGURATION_INVALID", "Current Windows user SID is unavailable.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }
}

internal static class StrictJson
{
    public static void RejectDuplicateFields(string json, string documentName)
    {
        using var document = JsonDocument.Parse(json);
        RejectDuplicateFields(document.RootElement, documentName);
    }

    private static void RejectDuplicateFields(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new BridgeException("CONFIGURATION_INVALID", $"Duplicate field in {path}.");
                }
                RejectDuplicateFields(property.Value, $"{path}.{property.Name}");
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                RejectDuplicateFields(item, $"{path}[{index++}]");
            }
        }
    }
}
