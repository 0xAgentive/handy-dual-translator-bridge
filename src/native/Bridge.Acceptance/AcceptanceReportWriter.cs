using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed record AcceptanceReportWriteResult(
    string ReportPath,
    string ReportSha256,
    string LedgerEntryPath,
    string LedgerEntrySha256,
    ProductReadinessAcceptanceReport Report);

public sealed record AcceptanceGateEvaluation(
    ProductReadinessGateSet DerivedReadiness,
    IReadOnlyList<ProductReadinessP0Gate> P0Gates);

public static class AcceptanceGateEvaluator
{
    private static readonly IReadOnlySet<string> RequiredFaults = new HashSet<string>(StringComparer.Ordinal)
    {
        AcceptanceFaultIds.WebDisabled,
        AcceptanceFaultIds.WebTimeout,
        AcceptanceFaultIds.WebEmptyResult,
        AcceptanceFaultIds.LocalUnavailable,
        AcceptanceFaultIds.NativeDisconnect,
        AcceptanceFaultIds.CancelThenLateResult
    };

    public static AcceptanceGateEvaluation Evaluate(IReadOnlyList<AcceptanceRunRecord> records)
    {
        var passed = records.Where(record => record.Outcome.GateStatus == P0GateState.Pass).ToArray();
        var translated = records.Where(record => record.Route.ProviderId != "ordinary_handy").ToArray();
        var web = records.Where(record =>
            record.CaseId.StartsWith("web.physical.", StringComparison.Ordinal)).ToArray();
        var local = records.Where(record =>
            record.CaseId.StartsWith("local.physical.", StringComparison.Ordinal)).ToArray();
        var ordinary = records.Where(record =>
            record.CaseId.StartsWith("ordinary.", StringComparison.Ordinal)).ToArray();
        var faults = records.Where(record => RequiredFaults.Contains(record.Fault.FaultId)).ToArray();
        var hotkey = records.Where(record =>
            record.CaseId.StartsWith("hotkey.candidate.", StringComparison.Ordinal)).ToArray();
        var effectiveHotkey = hotkey.Where(IsPass).Take(1).ToArray();
        var allPhysical = records.Where(record =>
            record.CaseId.StartsWith("web.physical.", StringComparison.Ordinal) ||
            record.CaseId.StartsWith("local.physical.", StringComparison.Ordinal) ||
            record.CaseId.StartsWith("ordinary.", StringComparison.Ordinal) ||
            record.CaseId.StartsWith("fault.", StringComparison.Ordinal))
            .Concat(effectiveHotkey).ToArray();

        var handyDetected = passed.Any(record =>
            record.Handy.Telemetry.ChannelAuthenticated && record.Handy.Telemetry.CapturedSamples > 0);
        var handyConfigured = records.Count > 0 && records.All(record =>
            record.Handy.FailurePolicy == "block" && !record.Route.FallbackUsed);
        var hotkeyConfigured = translated.Any(record =>
            record.Hotkey.RegistrationSucceeded && record.Hotkey.EffectiveBinding is not null &&
            record.Handy.OrdinaryBinding != record.Hotkey.EffectiveBinding);
        var hotkeyTested = hotkey.Any(IsPass) || translated.Any(record =>
            IsPass(record) && record.Hotkey.PhysicalKeypress &&
            record.Handy.Telemetry.TriggerOrigin == "global_shortcut");
        var failClosed = RequiredFaults.IsSubsetOf(
            faults.Where(IsPass).Select(record => record.Fault.FaultId).ToHashSet(StringComparer.Ordinal));
        var physicalMatrix = web.Count(IsPass) >= 19 && local.Count(IsPass) >= 3 && ordinary.Count(IsPass) >= 3;

        var derived = new ProductReadinessGateSet
        {
            HandyDetected = GateState(handyDetected),
            HandyConfigured = GateState(handyConfigured),
            TranslatedHotkeyConfigured = GateState(hotkeyConfigured),
            TranslatedHotkeyTested = GateState(hotkeyTested),
            FailClosedProven = GateState(failClosed),
            LastEndToEndSmoke = GateState(physicalMatrix)
        };

        var gates = Enumerable.Range(1, 40)
            .Select(number => NotEvaluated(number, records, "Evidence for this release-stage gate is produced outside the physical wizard."))
            .ToArray();
        Set(gates, EvaluateGate(10, web, web.Length >= 19 && web.All(IsPass),
            "Physical Google Web records have correlated strict provenance."));
        Set(gates, EvaluateGate(17, web.Concat(local).ToArray(), web.Any(IsPass) && local.Any(IsPass) &&
            web.Concat(local).All(record => !record.Route.FallbackUsed),
            "Provider-specific physical records prove that automatic provider switching was not used."));
        Set(gates, EvaluateGate(18, records, records.Count > 0 &&
            records.Select(record => record.Candidate.HandySha256).Distinct(StringComparer.Ordinal).Count() == 1,
            "Every physical record is bound to one frozen patched Handy identity."));
        var translatedHotkey = hotkey.Length > 0 ? hotkey : translated.Where(record =>
            record.Hotkey.PhysicalKeypress && record.Handy.Telemetry.TriggerOrigin == "global_shortcut").ToArray();
        Set(gates, EvaluateGate(20, translatedHotkey, translatedHotkey.Any(IsPass),
            "A translated candidate produced an authenticated global-hotkey event."));
        Set(gates, EvaluateGate(21, allPhysical, allPhysical.Length > 0 &&
            allPhysical.All(record => !record.Hotkey.SystemMenuObserved),
            "No controlled physical case observed a Windows system menu."));
        Set(gates, EvaluateGate(22, allPhysical, allPhysical.Length > 0 &&
            allPhysical.All(record => record.Handy.Telemetry.GlobalShortcutCallbackCount == 1 &&
                                      record.Handy.Telemetry.RecordingStartedCount == 1 &&
                                      !record.Handy.Telemetry.RepeatDetected &&
                                      record.Hotkey.CallbackCount == 1 &&
                                      record.Hotkey.RecordingSessionCount == 1 &&
                                      !record.Hotkey.RepeatDetected && record.Hotkey.RequestCount <= 1),
            "Measured callback, recording and request counts show one logical trigger."));
        Set(gates, EvaluateGate(23, allPhysical, allPhysical.Length > 0 &&
            allPhysical.All(record => record.Focus.Unchanged &&
                                      record.Focus.ForegroundTrace.All(item => item.TargetForeground)),
            "Event-driven foreground traces remained on the controlled target."));
        Set(gates, EvaluateGate(24, allPhysical, allPhysical.Length > 0 &&
            allPhysical.All(record => record.Handy.Telemetry.CapturedSamples > 0 &&
                                      record.Handy.Telemetry.AudioDurationMilliseconds > 0 &&
                                      record.Handy.Telemetry.ZeroSample == false),
            "Authenticated Handy audio lifecycle events contain nonzero capture metrics."));
        Set(gates, EvaluateGate(25, allPhysical, allPhysical.Length > 0 &&
            allPhysical.All(record => record.Handy.Telemetry.AsrSuccess == true &&
                                      record.Handy.Telemetry.AsrHmac is not null &&
                                      record.Handy.Telemetry.AsrChars > 0),
            "Authenticated Handy ASR events contain session HMACs and character counts."));
        Set(gates, EvaluateGate(26, ordinary, ordinary.Length >= 3 && ordinary.Count(IsPass) >= 3,
            "Three ordinary dictations correlate Handy ASR, paste, and Probe delta with zero Bridge requests."));
        Set(gates, EvaluateGate(27, web, web.Length >= 19 && web.Count(IsPass) >= 19,
            "Required physical Google Web dictations correlate the complete ASR-to-insertion chain."));
        var successfulInsertions = web.Concat(local).Concat(ordinary).Where(record =>
            record.Fault.FaultId == AcceptanceFaultIds.None).ToArray();
        Set(gates, EvaluateGate(28, successfulInsertions, successfulInsertions.Length >= 25 &&
            successfulInsertions.All(record => IsPass(record) &&
                                               record.Handy.Telemetry.PasteCompletionCount == 1 &&
                                               record.Insertion.LogicalInsertionCount == 1),
            "Every successful physical record has one Handy paste completion and one Probe insertion."));
        Set(gates, EvaluateGate(29, allPhysical, allPhysical.Length > 0 &&
            allPhysical.All(record => !record.Insertion.LateDeltaObserved &&
                                      record.Insertion.ObservationWindowMs >=
                                      (record.Outcome.Status == "success" ? 5000 : 20000)),
            "Bounded extended observation found no stale or late insertion."));
        Set(gates, EvaluateGate(30, local, local.Length >= 3 && local.Count(IsPass) >= 3,
            "Three physical local-provider dictations inserted exactly once."));
        Set(gates, FaultGate(31, faults, AcceptanceFaultIds.WebDisabled));
        Set(gates, FaultGate(32, faults, AcceptanceFaultIds.WebTimeout));
        Set(gates, FaultGate(33, faults, AcceptanceFaultIds.WebEmptyResult));
        var unavailable = faults.Where(record => record.Fault.FaultId is
            AcceptanceFaultIds.LocalUnavailable or AcceptanceFaultIds.NativeDisconnect).ToArray();
        Set(gates, EvaluateGate(34, unavailable, unavailable.Length >= 2 && unavailable.All(IsPass),
            "Local-unavailable and native-disconnect faults remained fail-closed."));
        Set(gates, FaultGate(35, faults, AcceptanceFaultIds.CancelThenLateResult));

        return new AcceptanceGateEvaluation(derived, gates);
    }

    private static ProductReadinessP0Gate FaultGate(
        int number,
        IReadOnlyList<AcceptanceRunRecord> records,
        string faultId)
    {
        var selected = records.Where(record => record.Fault.FaultId == faultId).ToArray();
        return EvaluateGate(number, selected, selected.Length >= 1 && selected.Any(IsPass),
            $"The {faultId} fault has authoritative no-paste and recovery evidence.");
    }

    private static ProductReadinessP0Gate EvaluateGate(
        int number,
        IReadOnlyList<AcceptanceRunRecord> records,
        bool passed,
        string passReason)
    {
        if (records.Count == 0)
        {
            return NotEvaluated(number, records, "Required correlated run records are absent.");
        }
        return Build(number, passed ? P0GateState.Pass : P0GateState.Fail, records,
            passed ? passReason : "One or more required correlated run records did not pass.");
    }

    private static ProductReadinessP0Gate NotEvaluated(
        int number,
        IReadOnlyList<AcceptanceRunRecord> records,
        string reason) => Build(number, P0GateState.NotEvaluated, records, reason);

    private static ProductReadinessP0Gate Build(
        int number,
        string status,
        IReadOnlyList<AcceptanceRunRecord> records,
        string reason)
    {
        var evidence = records.SelectMany(record => record.Evidence.Locators)
            .Distinct(StringComparer.Ordinal).ToArray();
        var artifacts = records.Select(record => record.Candidate.SourceSha256)
            .Distinct(StringComparer.Ordinal).ToArray();
        return new ProductReadinessP0Gate
        {
            Id = $"P0-{number:D2}",
            Status = status,
            EvidenceLocators = evidence,
            ArtifactIdentities = artifacts,
            CaseIds = records.Select(record => record.CaseId).Distinct(StringComparer.Ordinal).ToArray(),
            RunIds = records.Select(record => record.RunId).Distinct().ToArray(),
            Reason = reason
        };
    }

    private static void Set(ProductReadinessP0Gate[] gates, ProductReadinessP0Gate value) =>
        gates[int.Parse(value.Id.AsSpan(3)) - 1] = value;

    private static bool IsPass(AcceptanceRunRecord record) =>
        record.Outcome.GateStatus == P0GateState.Pass && !record.Outcome.CriticalFailure;

    private static string GateState(bool passed) => passed ? ReadinessGateState.Pass : ReadinessGateState.Fail;
}

public sealed class AcceptanceReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    private readonly string _root;

    public AcceptanceReportWriter(string evidenceDirectory) =>
        _root = Path.GetFullPath(evidenceDirectory);

    public AcceptanceReportWriteResult Write(
        AcceptanceSessionHandle session,
        string runRecordsJsonlPath,
        string handySettingsSha256,
        ProductReadinessTracker readiness)
    {
        var recordsPath = Path.GetFullPath(runRecordsJsonlPath);
        var records = LoadAndValidateRecords(recordsPath, session.SessionId);
        if (!AcceptanceCandidateIdentity.IsSha256(handySettingsSha256))
        {
            throw new InvalidDataException("Acceptance report Handy settings hash is invalid.");
        }

        var firstCandidate = records[0].Candidate;
        var candidateFreezeSha256 = records[0].CandidateFreezeSha256;
        if (records.Any(record => record.Candidate != firstCandidate) ||
            records.Any(record => record.CandidateFreezeSha256 != candidateFreezeSha256) ||
            firstCandidate.Version != BridgeConstants.ProductVersion)
        {
            throw new InvalidDataException("Acceptance records contain mixed candidate identities.");
        }

        var evaluation = AcceptanceGateEvaluator.Evaluate(records);
        var criticalFailures = records.Count(record => record.Outcome.CriticalFailure);
        var ledgerId = $"owner-{session.SessionId:N}";
        var passCount = evaluation.P0Gates.Count(gate => gate.Status == P0GateState.Pass);
        var failCount = evaluation.P0Gates.Count(gate => gate.Status == P0GateState.Fail);
        var notEvaluatedCount = evaluation.P0Gates.Count(gate => gate.Status == P0GateState.NotEvaluated);
        var notApplicableCount = evaluation.P0Gates.Count(gate => gate.Status == P0GateState.NotApplicable);
        var report = new ProductReadinessAcceptanceReport
        {
            SchemaVersion = "3.0",
            SessionId = session.SessionId,
            LedgerId = ledgerId,
            CandidateVersion = firstCandidate.Version,
            CandidateFreezeSha256 = candidateFreezeSha256,
            OperatorId = session.OperatorId,
            ReportStatus = criticalFailures == 0 && passCount == 40 ? "pass" : "fail",
            RunRecordCount = records.Count,
            CriticalFailureCount = criticalFailures,
            RunRecordsSha256 = HashFile(recordsPath),
            HandySettingsSha256 = handySettingsSha256,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            P0Total = 40,
            P0Pass = passCount,
            P0Fail = failCount,
            P0NotEvaluated = notEvaluatedCount,
            P0NotApplicable = notApplicableCount,
            P0Gates = evaluation.P0Gates,
            DerivedReadiness = evaluation.DerivedReadiness
        };
        report.Validate();

        var reportsDirectory = Path.Combine(_root, "reports");
        var ledgerDirectory = Path.Combine(_root, "ledger");
        Directory.CreateDirectory(reportsDirectory);
        Directory.CreateDirectory(ledgerDirectory);
        CurrentUserFileSecurity.RestrictDirectory(_root);
        CurrentUserFileSecurity.RestrictDirectory(reportsDirectory);
        CurrentUserFileSecurity.RestrictDirectory(ledgerDirectory);
        var reportPath = Path.Combine(reportsDirectory, $"{session.SessionId:D}.json");
        WriteNew(reportPath, JsonSerializer.SerializeToUtf8Bytes(report, JsonOptions));
        var reportHash = HashFile(reportPath);

        var ledgerJsonlPath = Path.Combine(ledgerDirectory, "evidence-ledger.jsonl");
        var previousEntryHash = ReadLastEntryHash(ledgerJsonlPath);
        var ledger = new ProductReadinessLedgerEntry
        {
            SchemaVersion = "2.0",
            LedgerId = ledgerId,
            SessionId = session.SessionId,
            AcceptanceReportSha256 = reportHash,
            PreviousEntrySha256 = previousEntryHash,
            RecordedAtUtc = DateTimeOffset.UtcNow
        };
        ledger.Validate();
        var ledgerBytes = JsonSerializer.SerializeToUtf8Bytes(ledger, JsonOptions);
        var ledgerEntryPath = Path.Combine(ledgerDirectory, $"{ledgerId}.json");
        WriteNew(ledgerEntryPath, ledgerBytes);
        AppendLine(ledgerJsonlPath, ledgerBytes);
        var ledgerHash = HashFile(ledgerEntryPath);

        if (report.ReportStatus == "pass")
        {
            readiness.RecordValidatedAcceptanceReport(reportPath, ledgerEntryPath);
        }
        return new AcceptanceReportWriteResult(reportPath, reportHash, ledgerEntryPath, ledgerHash, report);
    }

    private static IReadOnlyList<AcceptanceRunRecord> LoadAndValidateRecords(string path, Guid sessionId)
    {
        var records = new List<AcceptanceRunRecord>();
        foreach (var line in File.ReadLines(path, new UTF8Encoding(false, true)))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            var record = JsonSerializer.Deserialize<AcceptanceRunRecord>(line, JsonOptions)
                         ?? throw new InvalidDataException("Acceptance run record is empty.");
            record.Validate();
            if (record.SessionId != sessionId || record.Evidence.RecordSha256 is null)
            {
                throw new InvalidDataException("Acceptance run record is not bound to this session.");
            }
            var unhashed = record with { Evidence = record.Evidence with { RecordSha256 = null } };
            var expectedHash = HashBytes(JsonSerializer.SerializeToUtf8Bytes(unhashed, JsonOptions));
            if (record.Evidence.RecordSha256 != expectedHash)
            {
                throw new InvalidDataException("Acceptance run record hash is invalid.");
            }
            records.Add(record);
        }
        if (records.Count == 0)
        {
            throw new InvalidDataException("Acceptance report requires run records.");
        }
        if (records.Select(record => record.RunId).Distinct().Count() != records.Count ||
            records.Select(record => record.CaseId).Distinct(StringComparer.Ordinal).Count() != records.Count ||
            HasDuplicate(records.Select(record => record.Request.RequestId)) ||
            HasDuplicate(records.Select(record => record.Request.GenerationId)) ||
            records.SelectMany(record => record.Handy.Telemetry.EventIds).GroupBy(id => id).Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("Acceptance case/run/request/event identities are not globally unique.");
        }
        return records;

        static bool HasDuplicate(IEnumerable<Guid?> values) => values.Where(value => value.HasValue)
            .GroupBy(value => value!.Value).Any(group => group.Count() > 1);
    }

    private static string? ReadLastEntryHash(string jsonlPath)
    {
        if (!File.Exists(jsonlPath))
        {
            return null;
        }
        var last = File.ReadLines(jsonlPath, new UTF8Encoding(false, true))
            .LastOrDefault(line => !string.IsNullOrWhiteSpace(line));
        return last is null ? null : HashBytes(Encoding.UTF8.GetBytes(last));
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.WriteByte((byte)'\n');
        stream.Flush(flushToDisk: true);
        CurrentUserFileSecurity.Restrict(path);
    }

    private static void AppendLine(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.WriteByte((byte)'\n');
        stream.Flush(flushToDisk: true);
        CurrentUserFileSecurity.Restrict(path);
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string HashBytes(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
