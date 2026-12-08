using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed record OwnerP0EvidenceIndexArtifact(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("locator")] string Locator,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("schema_id")] string SchemaId,
    [property: JsonPropertyName("schema_locator")] string SchemaLocator,
    [property: JsonPropertyName("schema_sha256")] string SchemaSha256);

public sealed record OwnerP0EvidenceIndex(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("schema_id")] string SchemaId,
    [property: JsonPropertyName("schema_locator")] string SchemaLocator,
    [property: JsonPropertyName("schema_sha256")] string SchemaSha256,
    [property: JsonPropertyName("candidate_version")] string CandidateVersion,
    [property: JsonPropertyName("candidate_freeze_sha256")] string CandidateFreezeSha256,
    [property: JsonPropertyName("artifacts")] IReadOnlyList<OwnerP0EvidenceIndexArtifact> Artifacts);

public sealed record OwnerP0EvidenceBinding(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("locator")] string Locator,
    [property: JsonPropertyName("recomputed_sha256")] string RecomputedSha256,
    [property: JsonPropertyName("schema_id")] string SchemaId,
    [property: JsonPropertyName("schema_sha256")] string SchemaSha256);

public sealed record OwnerP0DerivedGate(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("semantic_check_id")] string SemanticCheckId,
    [property: JsonPropertyName("semantic_check_version")] string SemanticCheckVersion,
    [property: JsonPropertyName("candidate_freeze_sha256")] string CandidateFreezeSha256,
    [property: JsonPropertyName("evidence")] IReadOnlyList<OwnerP0EvidenceBinding> Evidence,
    [property: JsonPropertyName("case_ids")] IReadOnlyList<string> CaseIds,
    [property: JsonPropertyName("run_ids")] IReadOnlyList<Guid> RunIds,
    [property: JsonPropertyName("reason")] string Reason);

public sealed record OwnerP0EvaluatorIdentity(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("sha256")] string Sha256);

public sealed record OwnerP0DerivedGateReport(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("candidate_version")] string CandidateVersion,
    [property: JsonPropertyName("candidate_freeze_sha256")] string CandidateFreezeSha256,
    [property: JsonPropertyName("evidence_index_sha256")] string EvidenceIndexSha256,
    [property: JsonPropertyName("evidence_set_sha256")] string EvidenceSetSha256,
    [property: JsonPropertyName("evaluator")] OwnerP0EvaluatorIdentity Evaluator,
    [property: JsonPropertyName("p0_total")] int P0Total,
    [property: JsonPropertyName("p0_pass")] int P0Pass,
    [property: JsonPropertyName("p0_fail")] int P0Fail,
    [property: JsonPropertyName("p0_not_evaluated")] int P0NotEvaluated,
    [property: JsonPropertyName("gates")] IReadOnlyList<OwnerP0DerivedGate> Gates)
{
    public void Validate()
    {
        var expectedIds = Enumerable.Range(1, 40).Select(value => $"P0-{value:D2}").ToArray();
        var actualIds = Gates.Select(gate => gate.Id).Order(StringComparer.Ordinal).ToArray();
        if (SchemaVersion != "3.0" || !AcceptanceCandidateIdentity.IsSha256(CandidateFreezeSha256) ||
            !AcceptanceCandidateIdentity.IsSha256(EvidenceIndexSha256) ||
            !AcceptanceCandidateIdentity.IsSha256(EvidenceSetSha256) ||
            Evaluator is not { Id: OwnerP0GateEvaluator.EvaluatorId, Version: OwnerP0GateEvaluator.EvaluatorVersion } ||
            !AcceptanceCandidateIdentity.IsSha256(Evaluator.Sha256) || P0Total != 40 || Gates.Count != 40 ||
            !actualIds.SequenceEqual(expectedIds) || P0Pass != Gates.Count(gate => gate.Status == P0GateState.Pass) ||
            P0Fail != Gates.Count(gate => gate.Status == P0GateState.Fail) ||
            P0NotEvaluated != Gates.Count(gate => gate.Status == P0GateState.NotEvaluated) ||
            P0Pass + P0Fail + P0NotEvaluated != 40)
        {
            throw new InvalidDataException("Derived owner P0 gate report is invalid.");
        }
        foreach (var gate in Gates)
        {
            if (gate.Status is not (P0GateState.Pass or P0GateState.Fail or P0GateState.NotEvaluated) ||
                gate.CandidateFreezeSha256 != CandidateFreezeSha256 || gate.Evidence.Count == 0 ||
                gate.Evidence.Select(item => item.Role).Distinct(StringComparer.Ordinal).Count() != gate.Evidence.Count ||
                gate.CaseIds.Count != gate.CaseIds.Distinct(StringComparer.Ordinal).Count() ||
                gate.RunIds.Count != gate.RunIds.Distinct().Count() || gate.RunIds.Any(id => id == Guid.Empty) ||
                string.IsNullOrWhiteSpace(gate.Reason) || gate.Reason.Length > 512)
            {
                throw new InvalidDataException($"Derived owner gate {gate.Id} is invalid.");
            }
        }
    }
}

public static class OwnerP0GateEvaluator
{
    public const string EvaluatorId = "handy.owner-p0-gate-evaluator";
    public const string EvaluatorVersion = "3.0";
    private const string IndexSchemaId = "urn:handy:owner-p0-evidence-index:3.0";

    private static readonly IReadOnlyDictionary<string, (string Leaf, string Id)> RoleSchemas =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            [OwnerEvidenceRoles.CandidateFreeze] = ("candidate-freeze.schema.v3.json", "urn:handy:candidate-freeze:3.0"),
            [OwnerEvidenceRoles.StaticValidation] = ("static-validation.schema.v3.json", "urn:handy:static-validation:3.0"),
            [OwnerEvidenceRoles.WebValidation] = ("web-validation.schema.v3.json", "urn:handy:web-validation:3.0"),
            [OwnerEvidenceRoles.LocalValidation] = ("local-validation.schema.v3.json", "urn:handy:local-validation:3.0"),
            [OwnerEvidenceRoles.PhysicalAcceptanceReport] = ("product-readiness-acceptance.schema.v3.json", "urn:handy:physical-acceptance-report:3.0"),
            [OwnerEvidenceRoles.PhysicalRunRecords] = ("acceptance-run-record.schema.json", "urn:handy-dual-translator:owner-acceptance-run:3.0"),
            [OwnerEvidenceRoles.DeterministicContent] = ("deterministic-content.schema.v3.json", "urn:handy:deterministic-content:3.0"),
            [OwnerEvidenceRoles.RollbackRestore] = ("rollback-restore.schema.v3.json", "urn:handy:rollback-restore:3.0"),
            [OwnerEvidenceRoles.OwnerApproval] = ("owner-approval.schema.v3.json", "urn:handy:owner-approval:3.0")
        };

    private static readonly JsonSerializerOptions StrictJson = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    public static OwnerP0DerivedGateReport Evaluate(
        string evidenceRoot,
        string evidenceIndexPath,
        string evaluatorSha256)
    {
        if (!AcceptanceCandidateIdentity.IsSha256(evaluatorSha256))
        {
            throw new InvalidDataException("Gate evaluator binary identity is invalid.");
        }
        var root = Path.GetFullPath(evidenceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException("Owner release evidence root does not exist.");
        }
        var indexPath = ResolveExistingFile(root, RelativeTo(root, evidenceIndexPath));
        var indexBytes = File.ReadAllBytes(indexPath);
        RejectDuplicateFields(indexBytes, "owner evidence index");
        var index = JsonSerializer.Deserialize<OwnerP0EvidenceIndex>(indexBytes, StrictJson)
                    ?? throw new InvalidDataException("Owner evidence index is empty.");
        ValidateIndex(root, index, indexBytes);

        var loaded = index.Artifacts.ToDictionary(
            artifact => artifact.Role,
            artifact => LoadArtifact(root, artifact),
            StringComparer.Ordinal);
        var freezeArtifact = loaded[OwnerEvidenceRoles.CandidateFreeze];
        if (freezeArtifact.Binding.RecomputedSha256 != index.CandidateFreezeSha256)
        {
            throw new InvalidDataException("Evidence index does not bind the recomputed candidate freeze.");
        }
        var freeze = CandidateFreezeDocument.Load(freezeArtifact.Path);
        if (freeze.Candidate.Version != index.CandidateVersion ||
            freeze.Candidate.GateEvaluatorSha256 != evaluatorSha256)
        {
            throw new InvalidDataException("Candidate freeze does not bind this evaluator/version.");
        }
        var indexSchemaLeaf = Path.GetFileName(index.SchemaLocator);
        if (!freeze.SchemaSha256.TryGetValue(indexSchemaLeaf, out var frozenIndexSchema) ||
            frozenIndexSchema != index.SchemaSha256)
        {
            throw new InvalidDataException("Candidate freeze does not bind the evidence-index schema.");
        }
        foreach (var source in index.Artifacts)
        {
            var schemaLeaf = Path.GetFileName(source.SchemaLocator);
            if (!freeze.SchemaSha256.TryGetValue(schemaLeaf, out var frozenSchema) ||
                frozenSchema != source.SchemaSha256)
            {
                throw new InvalidDataException($"Candidate freeze does not bind schema {schemaLeaf}.");
            }
        }
        foreach (var artifact in loaded.Values.Where(value => value.Binding.Role != OwnerEvidenceRoles.CandidateFreeze))
        {
            ValidateCandidateBinding(artifact, index.CandidateVersion, index.CandidateFreezeSha256);
        }

        var physicalRuns = LoadPhysicalRuns(loaded, index);
        ValidatePhysicalReportBinding(loaded, physicalRuns, index);
        var evidenceSetSha256 = ComputeEvidenceSetSha256(loaded.Values.Select(value => value.Binding));
        var context = new Context(index, freeze, loaded, physicalRuns, evidenceSetSha256,
            HashBytes(indexBytes), evaluatorSha256);
        var gates = new List<OwnerP0DerivedGate>(40);
        foreach (var definition in OwnerP0GateDefinitions.All)
        {
            gates.Add(EvaluateGate(definition, context, gates));
        }
        var report = new OwnerP0DerivedGateReport(
            "3.0",
            index.CandidateVersion,
            index.CandidateFreezeSha256,
            context.EvidenceIndexSha256,
            evidenceSetSha256,
            new OwnerP0EvaluatorIdentity(EvaluatorId, EvaluatorVersion, evaluatorSha256),
            40,
            gates.Count(gate => gate.Status == P0GateState.Pass),
            gates.Count(gate => gate.Status == P0GateState.Fail),
            gates.Count(gate => gate.Status == P0GateState.NotEvaluated),
            gates);
        report.Validate();
        return report;
    }

    public static byte[] Serialize(OwnerP0DerivedGateReport report)
    {
        report.Validate();
        return JsonSerializer.SerializeToUtf8Bytes(report, StrictJson);
    }

    private static OwnerP0DerivedGate EvaluateGate(
        OwnerP0GateDefinition definition,
        Context context,
        IReadOnlyList<OwnerP0DerivedGate> previous)
    {
        var bindings = definition.RequiredRoles
            .Where(context.Artifacts.ContainsKey)
            .Select(role => context.Artifacts[role].Binding)
            .OrderBy(binding => binding.Role, StringComparer.Ordinal)
            .ToArray();
        var missing = definition.RequiredRoles.Where(role => !context.Artifacts.ContainsKey(role)).ToArray();
        if (missing.Length > 0)
        {
            return Gate(definition, context, P0GateState.NotEvaluated, bindings,
                [], [], $"Required evidence is absent: {string.Join(", ", missing)}.");
        }

        var evaluation = definition.Id switch
        {
            "P0-01" => Static(context, node =>
                S(node, "git", "baseline_commit") == context.Freeze.BaselineGitCommit &&
                S(node, "git", "baseline_tree") == context.Freeze.BaselineGitTree &&
                S(node, "git", "candidate_commit") == context.Freeze.Candidate.GitCommit &&
                S(node, "git", "candidate_tree") == context.Freeze.Candidate.GitTree &&
                B(node, "git", "clean") && B(node, "git", "baseline_is_ancestor")),
            "P0-02" => Result(IsRc2OrLater(context.Index.CandidateVersion) &&
                context.Freeze.GitTag == $"v{context.Index.CandidateVersion}" && context.Freeze.GitStatusClean),
            "P0-03" => Static(context, node => B(node, "artifacts", "frozen_before_live") &&
                HasStrings(node, "artifacts", "frozen_roles", "source", "setup", "portable", "extension",
                    "bridge", "handy", "acceptance_probe", "gate_evaluator", "config")),
            "P0-04" => Static(context, node => B(node, "artifacts", "installed_executable_bytes_present") &&
                B(node, "artifacts", "installed_executable_hashes_match_freeze")),
            "P0-05" => Static(context, node => B(node, "lifecycle", "current_account") &&
                B(node, "lifecycle", "exact_frozen_bytes") && B(node, "lifecycle", "install") &&
                B(node, "lifecycle", "repair") && B(node, "lifecycle", "uninstall")),
            "P0-06" => Static(context, node => B(node, "artifacts", "installed_inventory_complete") &&
                B(node, "artifacts", "installed_inventory_hashes_match_freeze")),
            "P0-07" => Result(StaticBool(context, "architecture", "native_isolated_edge_consumer_dom") &&
                StaticBool(context, "architecture", "non_persistent_context") &&
                !StaticBool(context, "architecture", "main_profile_used") &&
                S(context.Json(OwnerEvidenceRoles.WebValidation), "provider_route") ==
                "native_isolated_edge_consumer_dom"),
            "P0-08" => Result(WebBound(context) && I(context.Json(OwnerEvidenceRoles.WebValidation), "normal_success_count") >= 55 &&
                WebSuite(context, "representative", 30) && WebSuite(context, "unicode", 10) &&
                WebSuite(context, "protected", 15)),
            "P0-09" => Result(WebBound(context) && WebSuite(context, "cancellation", 3) &&
                WebSuite(context, "timeout", 2) && B(context.Json(OwnerEvidenceRoles.WebValidation), "no_late_terminal") &&
                B(context.Json(OwnerEvidenceRoles.WebValidation), "no_late_insertion")),
            "P0-10" => Result(LocalBound(context) &&
                I(context.Json(OwnerEvidenceRoles.LocalValidation), "passed") >= 10 &&
                I(context.Json(OwnerEvidenceRoles.LocalValidation), "passed") ==
                I(context.Json(OwnerEvidenceRoles.LocalValidation), "total") &&
                B(context.Json(OwnerEvidenceRoles.LocalValidation), "readiness_isolated_from_web")),
            "P0-11" => Result(!StaticBool(context, "architecture", "automatic_provider_fallback") &&
                !B(context.Json(OwnerEvidenceRoles.WebValidation), "automatic_provider_fallback") &&
                !B(context.Json(OwnerEvidenceRoles.LocalValidation), "automatic_provider_fallback") &&
                context.PhysicalRuns.All(run => !run.Route.FallbackUsed && run.Handy.Telemetry.FallbackUsed is not true)),
            "P0-12" => Static(context, node => B(node, "security", "loopback_only") &&
                B(node, "security", "bearer_authenticated") && B(node, "security", "rejects_remote") &&
                B(node, "security", "rejects_unauthenticated")),
            "P0-13" => Static(context, node => B(node, "security", "current_user_pipe") &&
                B(node, "security", "current_user_native_messaging") &&
                S(node, "security", "extension_id") == context.Freeze.ExtensionId),
            "P0-14" => Static(context, node => B(node, "security", "source_scan_pass") &&
                I(node, "security", "forbidden_pattern_count") == 0),
            "P0-15" => Result(StaticBool(context, "security", "secret_scan_pass") &&
                StaticBool(context, "security", "plaintext_scan_pass") &&
                context.PhysicalRuns.All(run => !run.Privacy.AudioRetained && !run.Privacy.ContentLogged &&
                    !run.Privacy.WindowTitleLogged && !run.Privacy.ClipboardLogged &&
                    !run.Privacy.SecretsPresent && run.Privacy.RedactionPassed)),
            "P0-16" => Result(StaticString(context, "hotkey_baseline", "ordinary_binding") == context.Freeze.OrdinaryBinding &&
                StaticString(context, "hotkey_baseline", "original_settings_sha256") == context.Freeze.OriginalSettingsSha256 &&
                StaticBool(context, "hotkey_baseline", "resolved_from_protected_backup") &&
                S(context.Json(OwnerEvidenceRoles.RollbackRestore), "original", "ordinary_binding") == context.Freeze.OrdinaryBinding),
            "P0-17" => Runs(context, TranslatedSuccess, runs => runs.Any(run =>
                ApprovedHotkey(run.Hotkey.EffectiveBinding) && run.Hotkey.RegistrationSucceeded)),
            "P0-18" => Runs(context, PhysicalAuthorityRuns, runs => runs.All(run =>
                run.Handy.Telemetry.TriggerOrigin == "global_shortcut" && run.Hotkey.TriggerOrigin == "global_shortcut")),
            "P0-19" => Runs(context, PhysicalAuthorityRuns, runs => runs.All(run =>
                !run.Hotkey.SystemMenuObserved && !run.Focus.SystemMenuWindowObserved)),
            "P0-20" => Runs(context, run => run.CaseId == "hotkey.long-hold", runs => runs.Count == 1 &&
                runs[0].Hotkey.CallbackCount == 1 && runs[0].Hotkey.RecordingSessionCount == 1 &&
                runs[0].Hotkey.RequestCount == 1 && !runs[0].Hotkey.RepeatDetected &&
                !runs[0].Handy.Telemetry.RepeatDetected),
            "P0-21" => Runs(context, PhysicalSuccess, runs => runs.All(run =>
                run.Handy.Telemetry.SelectedDeviceHmac is not null && run.Handy.Telemetry.CapturedSamples > 0)),
            "P0-22" => Runs(context, PhysicalSuccess, runs => runs.All(run =>
                run.Handy.Telemetry.AudioDurationMilliseconds > 0 && run.Handy.Telemetry.ZeroSample == false)),
            "P0-23" => Result(Physical(context, PhysicalSuccess).All(run =>
                    run.ContentBinding is { Lane: "physical_marker", MarkerMatched: true } &&
                    Same(run.ContentBinding.ExpectedMarkerHmac, run.ContentBinding.ObservedMarkerHmac)) &&
                DeterministicCasesPass(context, "format.multiline", "format.boundary-whitespace", "format.zwj-zwnj")),
            "P0-24" => Runs(context, TranslatedPhysical, runs => runs.All(run =>
                Same(run.Handy.Telemetry.AsrHmac, run.Handy.Telemetry.PostprocessSourceHmac, run.Request.SourceHmac))),
            "P0-25" => Runs(context, TranslatedSuccess, runs => runs.All(run =>
                Same(run.Request.BridgeResultHmac, run.Handy.Telemetry.PostprocessResultHmac,
                    run.Handy.Telemetry.PasteResultHmac))),
            "P0-26" => Runs(context, PhysicalSuccess, runs => runs.All(run =>
                Same(run.Insertion.InsertedDeltaHmac, run.TargetWitness.DeltaHmac,
                    run.Route.ProviderId == "ordinary_handy" ? run.Handy.Telemetry.AsrHmac : run.Request.BridgeResultHmac))),
            "P0-27" => Runs(context, PhysicalSuccess, runs => runs.All(run =>
                run.Hotkey.RecordingSessionCount == 1 && run.Request.BridgeTerminalCount ==
                    (run.Route.ProviderId == "ordinary_handy" ? 0 : 1) &&
                run.Handy.Telemetry.PasteAttemptCount == 1 && run.Handy.Telemetry.PasteCompletionCount == 1 &&
                run.Insertion.LogicalInsertionCount == 1 && run.TargetWitness.LogicalInsertionCount == 1)),
            "P0-28" => Runs(context, TranslatedSuccess, runs => runs.All(run => run.Focus.Unchanged &&
                run.Focus.ForegroundTrace.All(item => item.TargetForeground &&
                    item.EdgeProcess == (run.TargetWitness.TargetKind == "edge_textarea")) &&
                run.Focus.EdgeVisibleWindowsAfter == run.Focus.EdgeVisibleWindowsBefore)),
            "P0-29" => External(context, "external.notepad", "notepad", "uia_text"),
            "P0-30" => External(context, "external.edge-textarea", "edge_textarea", "local_dom_harness"),
            "P0-31" => External(context, "external.codex-composer", "codex_composer", "uia_text"),
            "P0-32" => External(context, "external.vscode-editor", "vscode_editor", "uia_text"),
            "P0-33" => Result(DeterministicCasesPass(context, "format.multiline", "format.boundary-whitespace", "format.zwj-zwnj") &&
                Physical(context, run => run.CaseId == "external.vscode-editor").Any(run => IsPass(run))),
            "P0-34" => Runs(context, run => run.CaseId.StartsWith("repeat.identical.", StringComparison.Ordinal), runs =>
                runs.Count >= 3 && runs.All(IsPass) && runs.Select(run => run.Request.SourceHmac).Distinct(StringComparer.Ordinal).Count() == 1 &&
                runs.Select(run => run.Request.GenerationId).Distinct().Count() == runs.Count),
            "P0-35" => Faults(context, AcceptanceFaultIds.WebDisabled, requireUi: true),
            "P0-36" => Result(FaultPass(context, AcceptanceFaultIds.WebTimeout, requireUi: true) &&
                FaultPass(context, AcceptanceFaultIds.CancelThenLateResult, requireUi: true)),
            "P0-37" => Result(FaultPass(context, AcceptanceFaultIds.LocalUnavailable, requireUi: true) &&
                FaultPass(context, AcceptanceFaultIds.NativeDisconnect, requireUi: true)),
            "P0-38" => Runs(context, run => run.Fault.FaultId != AcceptanceFaultIds.None, runs => runs.All(run =>
                IsPass(run) && run.UiWitness.NotificationEmitted && run.UiWitness.RecoveryStateCreated &&
                run.UiWitness.NotificationUiObserved && run.UiWitness.RecoveryControlObserved &&
                run.UiWitness.Visible && run.UiWitness.Enabled)),
            "P0-39" => Rollback(context),
            "P0-40" => OwnerApproval(context, previous),
            _ => throw new InvalidOperationException($"Unknown gate definition {definition.Id}.")
        };
        var selected = SelectRunsForGate(definition.Id, context.PhysicalRuns);
        return Gate(definition, context, evaluation.Passed ? P0GateState.Pass : P0GateState.Fail,
            bindings, selected.Select(run => run.CaseId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            selected.Select(run => run.RunId).Distinct().Order().ToArray(), evaluation.Reason);
    }

    private static Evaluation Static(Context context, Func<JsonObject, bool> check) =>
        Result(check(context.Json(OwnerEvidenceRoles.StaticValidation)));

    private static Evaluation Runs(
        Context context,
        Func<AcceptanceRunRecord, bool> selector,
        Func<IReadOnlyList<AcceptanceRunRecord>, bool> check)
    {
        var selected = Physical(context, selector);
        return Result(selected.Count > 0 && check(selected));
    }

    private static Evaluation External(Context context, string caseId, string targetKind, string observerKind) =>
        Runs(context, run => run.CaseId == caseId, runs => runs.Count == 1 && IsPass(runs[0]) &&
            runs[0].TargetWitness.TargetKind == targetKind && runs[0].TargetWitness.ObserverKind == observerKind &&
            runs[0].TargetWitness.ObjectiveReadback && runs[0].TargetWitness.LogicalInsertionCount == 1 &&
            Same(runs[0].TargetWitness.DeltaHmac, runs[0].Insertion.InsertedDeltaHmac));

    private static Evaluation Faults(Context context, string faultId, bool requireUi) =>
        Result(FaultPass(context, faultId, requireUi));

    private static bool FaultPass(Context context, string faultId, bool requireUi)
    {
        var runs = Physical(context, run => run.Fault.FaultId == faultId);
        return runs.Count == 1 && runs.All(run => IsPass(run) && run.Insertion.LogicalInsertionCount == 0 &&
            run.TargetWitness.LogicalInsertionCount == 0 && !run.Insertion.LateDeltaObserved &&
            run.Handy.Telemetry.PasteAttemptCount == 0 && run.Handy.Telemetry.PasteCompletionCount == 0 &&
            !run.Route.FallbackUsed && (!requireUi || (run.UiWitness.NotificationUiObserved &&
                run.UiWitness.RecoveryControlObserved && run.UiWitness.Visible && run.UiWitness.Enabled)));
    }

    private static Evaluation Rollback(Context context)
    {
        var node = context.Json(OwnerEvidenceRoles.RollbackRestore);
        var candidate = O(node, "candidate_restore");
        return Result(B(node, "original", "restored") && S(node, "original", "handy_sha256") ==
            context.Freeze.OriginalHandySha256 && S(node, "original", "signature_status") == "Valid" &&
            S(node, "original", "settings_sha256") == context.Freeze.OriginalSettingsSha256 &&
            B(node, "original", "ordinary_notepad_smoke") && B(node, "original", "google_processes_absent") &&
            B(candidate, "restored") && B(candidate, "ordinary_smoke") && B(candidate, "translated_web_smoke") &&
            B(candidate, "fail_closed_smoke") && B(candidate, "installed_hashes_match_freeze"));
    }

    private static Evaluation OwnerApproval(Context context, IReadOnlyList<OwnerP0DerivedGate> previous)
    {
        var node = context.Json(OwnerEvidenceRoles.OwnerApproval);
        return Result(previous.Count == 39 && previous.All(gate => gate.Status == P0GateState.Pass) &&
            S(node, "evidence_set_sha256") == context.EvidenceSetSha256 &&
            S(node, "evaluator_sha256") == context.EvaluatorSha256 &&
            B(node, "owner_local_risk_accepted") && B(node, "unsigned_setup_accepted") &&
            B(node, "patched_handy_accepted") && S(node, "decision") == "approve_owner_local" &&
            !string.IsNullOrWhiteSpace(S(node, "owner_identity_label")));
    }

    private static bool DeterministicCasesPass(Context context, params string[] required)
    {
        var root = context.Json(OwnerEvidenceRoles.DeterministicContent);
        if (root["cases"] is not JsonArray cases)
        {
            return false;
        }
        var byId = cases.OfType<JsonObject>().Where(item => item["case_id"] is JsonValue)
            .ToDictionary(item => S(item, "case_id"), StringComparer.Ordinal);
        return required.All(id => byId.TryGetValue(id, out var item) && B(item, "fixture_wav_verified") &&
            B(item, "exact_fingerprint_match") && B(item, "insertion_match") &&
            AcceptanceCandidateIdentity.IsSha256(S(item, "fixture_sha256")));
    }

    private static bool WebBound(Context context) =>
        S(context.Json(OwnerEvidenceRoles.WebValidation), "candidate_version") == context.Index.CandidateVersion &&
        S(context.Json(OwnerEvidenceRoles.WebValidation), "candidate_freeze_sha256") == context.Index.CandidateFreezeSha256;

    private static bool LocalBound(Context context) =>
        S(context.Json(OwnerEvidenceRoles.LocalValidation), "candidate_version") == context.Index.CandidateVersion &&
        S(context.Json(OwnerEvidenceRoles.LocalValidation), "candidate_freeze_sha256") == context.Index.CandidateFreezeSha256 &&
        S(context.Json(OwnerEvidenceRoles.LocalValidation), "provider_id") == BridgeConstants.ChromiumLocalProviderId;

    private static bool WebSuite(Context context, string id, int minimum)
    {
        var suites = context.Json(OwnerEvidenceRoles.WebValidation)["suites"] as JsonArray;
        var suite = suites?.OfType<JsonObject>().SingleOrDefault(item => S(item, "id") == id);
        return suite is not null && I(suite, "run_count") >= minimum && I(suite, "pass_count") == I(suite, "run_count");
    }

    private static IReadOnlyList<AcceptanceRunRecord> SelectRunsForGate(
        string gateId,
        IReadOnlyList<AcceptanceRunRecord> runs) => gateId switch
        {
            "P0-17" or "P0-24" or "P0-25" or "P0-28" => runs.Where(TranslatedPhysical).ToArray(),
            "P0-20" => runs.Where(run => run.CaseId == "hotkey.long-hold").ToArray(),
            "P0-29" => runs.Where(run => run.CaseId == "external.notepad").ToArray(),
            "P0-30" => runs.Where(run => run.CaseId == "external.edge-textarea").ToArray(),
            "P0-31" => runs.Where(run => run.CaseId == "external.codex-composer").ToArray(),
            "P0-32" or "P0-33" => runs.Where(run => run.CaseId == "external.vscode-editor").ToArray(),
            "P0-34" => runs.Where(run => run.CaseId.StartsWith("repeat.identical.", StringComparison.Ordinal)).ToArray(),
            "P0-35" => runs.Where(run => run.Fault.FaultId == AcceptanceFaultIds.WebDisabled).ToArray(),
            "P0-36" => runs.Where(run => run.Fault.FaultId is AcceptanceFaultIds.WebTimeout or
                AcceptanceFaultIds.CancelThenLateResult).ToArray(),
            "P0-37" => runs.Where(run => run.Fault.FaultId is AcceptanceFaultIds.LocalUnavailable or
                AcceptanceFaultIds.NativeDisconnect).ToArray(),
            "P0-38" => runs.Where(run => run.Fault.FaultId != AcceptanceFaultIds.None).ToArray(),
            "P0-18" or "P0-19" or "P0-21" or "P0-22" or "P0-23" or "P0-26" or "P0-27" =>
                runs.ToArray(),
            _ => []
        };

    private static bool TranslatedSuccess(AcceptanceRunRecord run) =>
        TranslatedPhysical(run) && run.Outcome.Status == "success" && IsPass(run);

    private static bool TranslatedPhysical(AcceptanceRunRecord run) =>
        run.Route.ProviderId is BridgeConstants.GoogleTranslateWebProviderId or BridgeConstants.ChromiumLocalProviderId;

    private static bool PhysicalSuccess(AcceptanceRunRecord run) =>
        run.Outcome.Status == "success" && IsPass(run);

    private static bool PhysicalAuthorityRuns(AcceptanceRunRecord run) =>
        run.Hotkey.PhysicalKeypress && run.ContentBinding.Lane == "physical_marker";

    private static bool IsPass(AcceptanceRunRecord run) =>
        run.Outcome.GateStatus == P0GateState.Pass && !run.Outcome.CriticalFailure;

    private static IReadOnlyList<AcceptanceRunRecord> Physical(
        Context context,
        Func<AcceptanceRunRecord, bool> selector) => context.PhysicalRuns.Where(selector).ToArray();

    private static bool ApprovedHotkey(string? value) =>
        value is "alt+space" or "ctrl+alt+space" or "shift+alt+space" or "ctrl+shift+space";

    private static Evaluation Result(bool passed) =>
        new(passed, passed ? "Semantic check passed." : "Semantic check failed for the bound evidence.");

    private static OwnerP0DerivedGate Gate(
        OwnerP0GateDefinition definition,
        Context context,
        string status,
        IReadOnlyList<OwnerP0EvidenceBinding> evidence,
        IReadOnlyList<string> caseIds,
        IReadOnlyList<Guid> runIds,
        string reason) => new(
            definition.Id,
            status,
            definition.SemanticCheckId,
            definition.SemanticCheckVersion,
            context.Index.CandidateFreezeSha256,
            evidence.Count == 0 ? [context.Artifacts[OwnerEvidenceRoles.CandidateFreeze].Binding] : evidence,
            caseIds,
            runIds,
            reason);

    private static IReadOnlyList<AcceptanceRunRecord> LoadPhysicalRuns(
        IReadOnlyDictionary<string, LoadedArtifact> loaded,
        OwnerP0EvidenceIndex index)
    {
        if (!loaded.TryGetValue(OwnerEvidenceRoles.PhysicalRunRecords, out var artifact))
        {
            return [];
        }
        var records = new List<AcceptanceRunRecord>();
        foreach (var line in File.ReadLines(artifact.Path, new UTF8Encoding(false, true)))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            RejectDuplicateFields(Encoding.UTF8.GetBytes(line), "physical run record");
            var lineBytes = Encoding.UTF8.GetBytes(line);
            BoundJsonSchemaValidator.Validate(lineBytes, artifact.SchemaPath, "physical run record");
            var record = JsonSerializer.Deserialize<AcceptanceRunRecord>(lineBytes, StrictJson)
                         ?? throw new InvalidDataException("Physical run record is empty.");
            record.Validate();
            if (record.Candidate.Version != index.CandidateVersion ||
                record.CandidateFreezeSha256 != index.CandidateFreezeSha256 || record.Evidence.RecordSha256 is null)
            {
                throw new InvalidDataException("Physical run record belongs to a stale or mixed candidate.");
            }
            var unhashed = record with { Evidence = record.Evidence with { RecordSha256 = null } };
            if (record.Evidence.RecordSha256 != HashBytes(JsonSerializer.SerializeToUtf8Bytes(unhashed, StrictJson)))
            {
                throw new InvalidDataException("Physical run record self-hash is invalid.");
            }
            records.Add(record);
        }
        if (records.Select(record => record.RunId).Distinct().Count() != records.Count ||
            records.Select(record => record.CaseId).Distinct(StringComparer.Ordinal).Count() != records.Count ||
            records.Select(record => record.SessionId).Distinct().Count() > 1 ||
            HasDuplicate(records.Select(record => record.Request.RequestId)) ||
            HasDuplicate(records.Select(record => record.Request.GenerationId)) ||
            records.SelectMany(record => record.Handy.Telemetry.EventIds)
                .GroupBy(id => id).Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("Physical evidence contains duplicate or mixed case/run identities.");
        }
        return records;

        static bool HasDuplicate(IEnumerable<Guid?> values) => values.Where(value => value.HasValue)
            .GroupBy(value => value!.Value).Any(group => group.Count() > 1);
    }

    private static void ValidatePhysicalReportBinding(
        IReadOnlyDictionary<string, LoadedArtifact> loaded,
        IReadOnlyList<AcceptanceRunRecord> runs,
        OwnerP0EvidenceIndex index)
    {
        var hasReport = loaded.TryGetValue(OwnerEvidenceRoles.PhysicalAcceptanceReport, out var report);
        var hasRuns = loaded.TryGetValue(OwnerEvidenceRoles.PhysicalRunRecords, out var runArtifact);
        if (hasReport != hasRuns)
        {
            throw new InvalidDataException("Physical report and run records must be supplied together.");
        }
        if (!hasReport || report is null || runArtifact is null)
        {
            return;
        }
        var node = report.Json ?? throw new InvalidDataException("Physical acceptance report must be JSON.");
        if (S(node, "candidate_version") != index.CandidateVersion ||
            S(node, "candidate_freeze_sha256") != index.CandidateFreezeSha256 ||
            S(node, "run_records_sha256") != runArtifact.Binding.RecomputedSha256 ||
            I(node, "run_record_count") != runs.Count ||
            (runs.Count > 0 && S(node, "session_id") != runs[0].SessionId.ToString("D")))
        {
            throw new InvalidDataException("Physical report does not bind the exact run-record set/session.");
        }
    }

    private static void ValidateIndex(string root, OwnerP0EvidenceIndex index, byte[] indexBytes)
    {
        if (index.SchemaVersion != "3.0" || index.SchemaId != IndexSchemaId ||
            !IsRc2OrLater(index.CandidateVersion) ||
            !AcceptanceCandidateIdentity.IsSha256(index.CandidateFreezeSha256) ||
            index.Artifacts.Count == 0 || index.Artifacts.Select(item => item.Role).Distinct(StringComparer.Ordinal).Count() !=
            index.Artifacts.Count || index.Artifacts.Any(item => !OwnerEvidenceRoles.All.Contains(item.Role)) ||
            index.Artifacts.Count(item => item.Role == OwnerEvidenceRoles.CandidateFreeze) != 1)
        {
            throw new InvalidDataException("Owner evidence index failed its strict contract.");
        }
        var schemaPath = ResolveExistingFile(root, index.SchemaLocator);
        if (HashFile(schemaPath) != index.SchemaSha256 || !SchemaId(schemaPath).Equals(index.SchemaId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Owner evidence index schema binding is invalid.");
        }
        BoundJsonSchemaValidator.Validate(indexBytes, schemaPath, "owner evidence index");
        foreach (var artifact in index.Artifacts)
        {
            if (!RoleSchemas.TryGetValue(artifact.Role, out var expectedSchema) ||
                Path.GetFileName(artifact.SchemaLocator) != expectedSchema.Leaf ||
                artifact.SchemaId != expectedSchema.Id ||
                !AcceptanceCandidateIdentity.IsSha256(artifact.Sha256) ||
                !AcceptanceCandidateIdentity.IsSha256(artifact.SchemaSha256) ||
                string.IsNullOrWhiteSpace(artifact.SchemaId))
            {
                throw new InvalidDataException($"Evidence artifact {artifact.Role} has an invalid identity.");
            }
            _ = ResolveExistingFile(root, artifact.Locator);
            _ = ResolveExistingFile(root, artifact.SchemaLocator);
        }
    }

    private static LoadedArtifact LoadArtifact(string root, OwnerP0EvidenceIndexArtifact artifact)
    {
        var path = ResolveExistingFile(root, artifact.Locator);
        var schemaPath = ResolveExistingFile(root, artifact.SchemaLocator);
        var recomputed = HashFile(path);
        var schemaHash = HashFile(schemaPath);
        if (recomputed != artifact.Sha256 || schemaHash != artifact.SchemaSha256 ||
            SchemaId(schemaPath) != artifact.SchemaId)
        {
            throw new InvalidDataException($"Evidence artifact {artifact.Role} failed locator/hash/schema binding.");
        }
        JsonObject? json = null;
        if (!path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = File.ReadAllBytes(path);
            RejectDuplicateFields(bytes, artifact.Role);
            BoundJsonSchemaValidator.Validate(bytes, schemaPath, artifact.Role);
            json = JsonNode.Parse(bytes)?.AsObject()
                   ?? throw new InvalidDataException($"Evidence artifact {artifact.Role} must be a JSON object.");
        }
        return new LoadedArtifact(path,
            new OwnerP0EvidenceBinding(artifact.Role, artifact.Locator.Replace('\\', '/'), recomputed,
                artifact.SchemaId, schemaHash), schemaPath, json);
    }

    private static void ValidateCandidateBinding(LoadedArtifact artifact, string version, string freezeSha256)
    {
        if (artifact.Binding.Role == OwnerEvidenceRoles.PhysicalRunRecords)
        {
            return;
        }
        var node = artifact.Json ?? throw new InvalidDataException($"Artifact {artifact.Binding.Role} is not JSON.");
        if (S(node, "candidate_version") != version || S(node, "candidate_freeze_sha256") != freezeSha256)
        {
            throw new InvalidDataException($"Artifact {artifact.Binding.Role} belongs to a stale candidate freeze.");
        }
    }

    private static string ComputeEvidenceSetSha256(IEnumerable<OwnerP0EvidenceBinding> bindings)
    {
        var canonical = string.Join("\n", bindings
            .Where(binding => binding.Role != OwnerEvidenceRoles.OwnerApproval)
            .OrderBy(binding => binding.Role, StringComparer.Ordinal)
            .Select(binding => $"{binding.Role}|{binding.RecomputedSha256}|{binding.SchemaSha256}"));
        return HashBytes(Encoding.UTF8.GetBytes(canonical));
    }

    private static string ResolveExistingFile(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) ||
            relative.Contains('\r') || relative.Contains('\n'))
        {
            throw new InvalidDataException("Evidence locator must be a safe relative path.");
        }
        var normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(root, normalized));
        var prefix = root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(path) ||
            File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException($"Evidence locator does not resolve to a regular file: {relative}");
        }
        return path;
    }

    private static string RelativeTo(string root, string path)
    {
        var full = Path.GetFullPath(path);
        var prefix = root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Evidence index must be inside the evidence root.");
        }
        return full[prefix.Length..];
    }

    private static string SchemaId(string schemaPath)
    {
        var bytes = File.ReadAllBytes(schemaPath);
        RejectDuplicateFields(bytes, "evidence schema");
        using var json = JsonDocument.Parse(bytes);
        return json.RootElement.TryGetProperty("$id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString() ?? string.Empty
            : string.Empty;
    }

    private static bool IsRc2OrLater(string value) =>
        value.StartsWith("0.5.0-rc.", StringComparison.Ordinal) &&
        int.TryParse(value.AsSpan("0.5.0-rc.".Length), out var number) && number >= 2;

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string HashBytes(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void RejectDuplicateFields(byte[] bytes, string context)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            Visit(document.RootElement);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{context} contains invalid JSON.", ex);
        }
        return;

        void Visit(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                    {
                        throw new InvalidDataException($"{context} contains a duplicate JSON field.");
                    }
                    Visit(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Visit(item);
                }
            }
        }
    }

    private static JsonObject O(JsonObject node, string key) =>
        node[key] as JsonObject ?? new JsonObject();

    private static string S(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<string>(out var result) ? result : string.Empty;

    private static string S(JsonObject node, string first, string second) => S(O(node, first), second);

    private static bool B(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<bool>(out var result) && result;

    private static bool B(JsonObject node, string first, string second) => B(O(node, first), second);

    private static int I(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<int>(out var result) ? result : int.MinValue;

    private static int I(JsonObject node, string first, string second) => I(O(node, first), second);

    private static bool HasStrings(JsonObject node, string first, string second, params string[] expected)
    {
        var array = O(node, first)[second] as JsonArray;
        var actual = array?.OfType<JsonValue>().Select(item => item.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                     ?? [];
        return expected.All(actual.Contains);
    }

    private static bool StaticBool(Context context, string first, string second) =>
        B(context.Json(OwnerEvidenceRoles.StaticValidation), first, second);

    private static string StaticString(Context context, string first, string second) =>
        S(context.Json(OwnerEvidenceRoles.StaticValidation), first, second);

    private static bool Same(params string?[] values) => values.Length > 1 && values.All(value => value is not null) &&
        values.Skip(1).All(value => string.Equals(values[0], value, StringComparison.Ordinal));

    private sealed record LoadedArtifact(
        string Path,
        OwnerP0EvidenceBinding Binding,
        string SchemaPath,
        JsonObject? Json);

    private sealed record Evaluation(bool Passed, string Reason);

    private sealed record Context(
        OwnerP0EvidenceIndex Index,
        CandidateFreezeDocument Freeze,
        IReadOnlyDictionary<string, LoadedArtifact> Artifacts,
        IReadOnlyList<AcceptanceRunRecord> PhysicalRuns,
        string EvidenceSetSha256,
        string EvidenceIndexSha256,
        string EvaluatorSha256)
    {
        public JsonObject Json(string role) =>
            Artifacts[role].Json ?? throw new InvalidDataException($"Evidence role {role} is not JSON.");
    }
}
