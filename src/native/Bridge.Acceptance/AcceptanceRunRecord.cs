using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed record AcceptanceCandidateIdentity(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("git_commit")] string GitCommit,
    [property: JsonPropertyName("git_tree")] string GitTree,
    [property: JsonPropertyName("source_sha256")] string SourceSha256,
    [property: JsonPropertyName("portable_sha256")] string PortableSha256,
    [property: JsonPropertyName("setup_sha256")] string SetupSha256,
    [property: JsonPropertyName("extension_sha256")] string ExtensionSha256,
    [property: JsonPropertyName("bridge_sha256")] string BridgeSha256,
    [property: JsonPropertyName("handy_sha256")] string HandySha256,
    [property: JsonPropertyName("acceptance_probe_sha256")] string AcceptanceProbeSha256,
    [property: JsonPropertyName("gate_evaluator_sha256")] string GateEvaluatorSha256,
    [property: JsonPropertyName("config_sha256")] string ConfigSha256)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Version) || !IsGitObject(GitCommit) || !IsGitObject(GitTree) ||
            !AllHashes().All(IsSha256))
        {
            throw new InvalidDataException("Acceptance candidate identity is incomplete or invalid.");
        }
    }

    private IEnumerable<string> AllHashes()
    {
        yield return SourceSha256;
        yield return PortableSha256;
        yield return SetupSha256;
        yield return ExtensionSha256;
        yield return BridgeSha256;
        yield return HandySha256;
        yield return AcceptanceProbeSha256;
        yield return GateEvaluatorSha256;
        yield return ConfigSha256;
    }

    internal static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(character => char.IsAsciiHexDigit(character) && !char.IsUpper(character));

    private static bool IsGitObject(string? value) =>
        value is { Length: 40 or 64 } && value.All(character => char.IsAsciiHexDigit(character) && !char.IsUpper(character));
}

public sealed record AcceptanceEnvironmentRecord(
    [property: JsonPropertyName("windows_version")] string WindowsVersion,
    [property: JsonPropertyName("edge_version")] string EdgeVersion,
    [property: JsonPropertyName("account_scope")] string AccountScope,
    [property: JsonPropertyName("target_application")] string TargetApplication,
    [property: JsonPropertyName("target_control_mode")] string TargetControlMode);

public sealed record AcceptanceRouteRecord(
    [property: JsonPropertyName("provider_id")] string ProviderId,
    [property: JsonPropertyName("model_id")] string? ModelId,
    [property: JsonPropertyName("fallback_used")] bool FallbackUsed,
    [property: JsonPropertyName("input_strategy")] string InputStrategy);

public sealed record AcceptanceHandyRecord(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("ordinary_binding")] string OrdinaryBinding,
    [property: JsonPropertyName("translated_binding")] string? TranslatedBinding,
    [property: JsonPropertyName("failure_policy")] string FailurePolicy,
    [property: JsonPropertyName("telemetry")] AcceptanceHandyTelemetryRecord Telemetry,
    [property: JsonPropertyName("rejected_event_reasons")] IReadOnlyList<string> RejectedEventReasons);

public sealed record AcceptanceHotkeyRecord(
    [property: JsonPropertyName("physical_keypress")] bool PhysicalKeypress,
    [property: JsonPropertyName("trigger_origin")] string? TriggerOrigin,
    [property: JsonPropertyName("system_menu_observed")] bool SystemMenuObserved,
    [property: JsonPropertyName("callback_count")] int CallbackCount,
    [property: JsonPropertyName("recording_session_count")] int RecordingSessionCount,
    [property: JsonPropertyName("request_count")] int RequestCount,
    [property: JsonPropertyName("repeat_detected")] bool RepeatDetected,
    [property: JsonPropertyName("requested_binding")] string? RequestedBinding,
    [property: JsonPropertyName("effective_binding")] string? EffectiveBinding,
    [property: JsonPropertyName("registration_succeeded")] bool RegistrationSucceeded,
    [property: JsonPropertyName("attempt")] int Attempt);

public sealed record AcceptanceForegroundEventRecord(
    [property: JsonPropertyName("monotonic_ms")] long MonotonicMilliseconds,
    [property: JsonPropertyName("process_hash")] string? ProcessHash,
    [property: JsonPropertyName("target_foreground")] bool TargetForeground,
    [property: JsonPropertyName("edge_process")] bool EdgeProcess);

public sealed record AcceptanceFocusRecord(
    [property: JsonPropertyName("before_process_hash")] string? BeforeProcessHash,
    [property: JsonPropertyName("after_process_hash")] string? AfterProcessHash,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("edge_visible_windows_before")] int EdgeVisibleWindowsBefore,
    [property: JsonPropertyName("edge_visible_windows_after")] int EdgeVisibleWindowsAfter,
    [property: JsonPropertyName("system_menu_window_observed")] bool SystemMenuWindowObserved,
    [property: JsonPropertyName("foreground_trace")] IReadOnlyList<AcceptanceForegroundEventRecord> ForegroundTrace);

public sealed record AcceptanceRequestRecord(
    [property: JsonPropertyName("request_id")] Guid? RequestId,
    [property: JsonPropertyName("generation_id")] Guid? GenerationId,
    [property: JsonPropertyName("bridge_request_count")] int BridgeRequestCount,
    [property: JsonPropertyName("bridge_terminal_count")] int BridgeTerminalCount,
    [property: JsonPropertyName("source_sha256")] string? SourceSha256,
    [property: JsonPropertyName("bridge_result_sha256")] string? BridgeResultSha256,
    [property: JsonPropertyName("source_hmac")] string? SourceHmac,
    [property: JsonPropertyName("bridge_result_hmac")] string? BridgeResultHmac,
    [property: JsonPropertyName("source_readback_sha256")] string? SourceReadbackSha256,
    [property: JsonPropertyName("page_result_sha256")] string? PageResultSha256,
    [property: JsonPropertyName("witness_result_sha256")] string? WitnessResultSha256,
    [property: JsonPropertyName("normalization_version")] string? NormalizationVersion,
    [property: JsonPropertyName("target_mutation_observed")] bool? TargetMutationObserved);

public sealed record AcceptanceInsertionRecord(
    [property: JsonPropertyName("logical_insertion_count")] int LogicalInsertionCount,
    [property: JsonPropertyName("inserted_delta_hmac")] string? InsertedDeltaHmac,
    [property: JsonPropertyName("inserted_delta_chars")] int InsertedDeltaChars,
    [property: JsonPropertyName("late_delta_observed")] bool LateDeltaObserved,
    [property: JsonPropertyName("observation_window_ms")] int ObservationWindowMs);

public sealed record AcceptanceTargetWitnessRecord(
    [property: JsonPropertyName("target_kind")] string TargetKind,
    [property: JsonPropertyName("observer_kind")] string ObserverKind,
    [property: JsonPropertyName("process_identity_hmac")] string? ProcessIdentityHmac,
    [property: JsonPropertyName("control_identity_hmac")] string? ControlIdentityHmac,
    [property: JsonPropertyName("objective_readback")] bool ObjectiveReadback,
    [property: JsonPropertyName("before_hmac")] string? BeforeHmac,
    [property: JsonPropertyName("after_hmac")] string? AfterHmac,
    [property: JsonPropertyName("delta_hmac")] string? DeltaHmac,
    [property: JsonPropertyName("logical_insertion_count")] int LogicalInsertionCount,
    [property: JsonPropertyName("owner_confirmation_supplementary")] bool OwnerConfirmationSupplementary);

public sealed record AcceptanceContentBindingRecord(
    [property: JsonPropertyName("lane")] string Lane,
    [property: JsonPropertyName("expected_marker_hmac")] string? ExpectedMarkerHmac,
    [property: JsonPropertyName("observed_marker_hmac")] string? ObservedMarkerHmac,
    [property: JsonPropertyName("marker_matched")] bool MarkerMatched,
    [property: JsonPropertyName("fixture_id")] string? FixtureId,
    [property: JsonPropertyName("fixture_sha256")] string? FixtureSha256);

public sealed record AcceptanceUiWitnessRecord(
    [property: JsonPropertyName("notification_emitted")] bool NotificationEmitted,
    [property: JsonPropertyName("recovery_state_created")] bool RecoveryStateCreated,
    [property: JsonPropertyName("notification_ui_observed")] bool NotificationUiObserved,
    [property: JsonPropertyName("recovery_control_observed")] bool RecoveryControlObserved,
    [property: JsonPropertyName("process_identity_hmac")] string? ProcessIdentityHmac,
    [property: JsonPropertyName("control_identity_hmac")] string? ControlIdentityHmac,
    [property: JsonPropertyName("category")] string? Category,
    [property: JsonPropertyName("error_code")] string? ErrorCode,
    [property: JsonPropertyName("visible")] bool Visible,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("observed_monotonic_ms")] long? ObservedMonotonicMilliseconds,
    [property: JsonPropertyName("owner_action_monotonic_ms")] long? OwnerActionMonotonicMilliseconds);

public sealed record AcceptanceFaultRecord(
    [property: JsonPropertyName("fault_id")] string FaultId,
    [property: JsonPropertyName("acceptance_mode")] bool AcceptanceMode,
    [property: JsonPropertyName("expired_after_case")] bool ExpiredAfterCase);

public sealed record AcceptanceOutcomeRecord(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("error_code")] string? ErrorCode,
    [property: JsonPropertyName("critical_failure")] bool CriticalFailure,
    [property: JsonPropertyName("gate_status")] string GateStatus,
    [property: JsonPropertyName("authority_reason")] string AuthorityReason);

public sealed record AcceptancePrivacyRecord(
    [property: JsonPropertyName("audio_retained")] bool AudioRetained = false,
    [property: JsonPropertyName("content_logged")] bool ContentLogged = false,
    [property: JsonPropertyName("window_title_logged")] bool WindowTitleLogged = false,
    [property: JsonPropertyName("clipboard_logged")] bool ClipboardLogged = false,
    [property: JsonPropertyName("secrets_present")] bool SecretsPresent = false,
    [property: JsonPropertyName("redaction_passed")] bool RedactionPassed = true);

public sealed record AcceptanceEvidenceRecord(
    [property: JsonPropertyName("record_sha256")] string? RecordSha256,
    [property: JsonPropertyName("acceptance_report_sha256")] string? AcceptanceReportSha256,
    [property: JsonPropertyName("ledger_id")] string? LedgerId,
    [property: JsonPropertyName("locators")] IReadOnlyList<string> Locators);

public sealed record AcceptanceRunRecord(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("fingerprint_algorithm")] string FingerprintAlgorithm,
    [property: JsonPropertyName("candidate_freeze_sha256")] string CandidateFreezeSha256,
    [property: JsonPropertyName("run_id")] Guid RunId,
    [property: JsonPropertyName("case_id")] string CaseId,
    [property: JsonPropertyName("session_id")] Guid SessionId,
    [property: JsonPropertyName("started_at")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("completed_at")] DateTimeOffset CompletedAt,
    [property: JsonPropertyName("candidate")] AcceptanceCandidateIdentity Candidate,
    [property: JsonPropertyName("environment")] AcceptanceEnvironmentRecord Environment,
    [property: JsonPropertyName("route")] AcceptanceRouteRecord Route,
    [property: JsonPropertyName("handy")] AcceptanceHandyRecord Handy,
    [property: JsonPropertyName("hotkey")] AcceptanceHotkeyRecord Hotkey,
    [property: JsonPropertyName("focus")] AcceptanceFocusRecord Focus,
    [property: JsonPropertyName("request")] AcceptanceRequestRecord Request,
    [property: JsonPropertyName("insertion")] AcceptanceInsertionRecord Insertion,
    [property: JsonPropertyName("target_witness")] AcceptanceTargetWitnessRecord TargetWitness,
    [property: JsonPropertyName("content_binding")] AcceptanceContentBindingRecord ContentBinding,
    [property: JsonPropertyName("ui_witness")] AcceptanceUiWitnessRecord UiWitness,
    [property: JsonPropertyName("fault")] AcceptanceFaultRecord Fault,
    [property: JsonPropertyName("outcome")] AcceptanceOutcomeRecord Outcome,
    [property: JsonPropertyName("privacy")] AcceptancePrivacyRecord Privacy,
    [property: JsonPropertyName("evidence")] AcceptanceEvidenceRecord Evidence)
{
    public void Validate()
    {
        Candidate.Validate();
        Handy.Telemetry.Validate();
        if (SchemaVersion != "3.0" || FingerprintAlgorithm != AcceptanceFingerprint.Algorithm ||
            !AcceptanceCandidateIdentity.IsSha256(CandidateFreezeSha256) ||
            RunId == Guid.Empty || SessionId == Guid.Empty || !HandyAcceptanceEvent.IsCaseId(CaseId) ||
            CompletedAt < StartedAt || Route.FallbackUsed || Handy.FailurePolicy != "block" ||
            Hotkey.CallbackCount is < 0 or > 16 || Hotkey.RecordingSessionCount is < 0 or > 16 ||
            Hotkey.RequestCount is < 0 or > 16 || Hotkey.Attempt is < 1 or > 2 ||
            Request.BridgeRequestCount is < 0 or > 4 || Request.BridgeTerminalCount is < 0 or > 2 ||
            Insertion.LogicalInsertionCount is < 0 or > 4 || Insertion.InsertedDeltaChars < 0 ||
            Insertion.ObservationWindowMs is < 5000 or > 45000 ||
            Focus.EdgeVisibleWindowsBefore < 0 || Focus.EdgeVisibleWindowsAfter < 0 ||
            Focus.ForegroundTrace.Count is < 1 or > 256 ||
            Privacy.AudioRetained || Privacy.ContentLogged || Privacy.WindowTitleLogged ||
            Privacy.ClipboardLogged || Privacy.SecretsPresent || !Privacy.RedactionPassed ||
            !AcceptanceFaultIds.All.Contains(Fault.FaultId) ||
            Outcome.GateStatus is not ("pass" or "fail" or "not_evaluated" or "not_applicable") ||
            TargetWitness.TargetKind is not ("insertion_probe" or "notepad" or "edge_textarea" or "codex_composer" or "vscode_editor") ||
            TargetWitness.ObserverKind is not ("probe_delta" or "uia_text" or "local_dom_harness" or "file_buffer") ||
            TargetWitness.LogicalInsertionCount is < 0 or > 4 ||
            ContentBinding.Lane is not ("physical_marker" or "deterministic_fixture" or "unbound") ||
            (ContentBinding.MarkerMatched != (ContentBinding.ExpectedMarkerHmac is not null &&
                                               ContentBinding.ObservedMarkerHmac is not null &&
                                               Same(ContentBinding.ExpectedMarkerHmac, ContentBinding.ObservedMarkerHmac))) ||
            (ContentBinding.FixtureId is null) != (ContentBinding.FixtureSha256 is null) ||
            UiWitness.ObservedMonotonicMilliseconds is < 0 || UiWitness.OwnerActionMonotonicMilliseconds is < 0)
        {
            throw new InvalidDataException("Acceptance run record failed the runtime contract.");
        }
        if (!string.Equals(Environment.TargetApplication, TargetWitness.TargetKind, StringComparison.Ordinal) ||
            !string.Equals(
                AcceptanceExternalTarget.ObserverKind(TargetWitness.TargetKind),
                TargetWitness.ObserverKind,
                StringComparison.Ordinal))
        {
            throw new InvalidDataException("Acceptance target witness is not bound to its application/observer.");
        }

        foreach (var hash in new[]
                 {
                     Focus.BeforeProcessHash, Focus.AfterProcessHash, Request.SourceSha256,
                     Request.BridgeResultSha256, Request.SourceReadbackSha256, Request.PageResultSha256,
                     Request.WitnessResultSha256, Evidence.RecordSha256, Evidence.AcceptanceReportSha256
                 }.Concat(Focus.ForegroundTrace.Select(item => item.ProcessHash)))
        {
            if (hash is not null && !AcceptanceCandidateIdentity.IsSha256(hash))
            {
                throw new InvalidDataException("Acceptance run record contains an invalid SHA-256 value.");
            }
        }
        foreach (var hmac in new[]
                 {
                     Request.SourceHmac, Request.BridgeResultHmac, Insertion.InsertedDeltaHmac,
                     TargetWitness.ProcessIdentityHmac, TargetWitness.ControlIdentityHmac,
                     TargetWitness.BeforeHmac, TargetWitness.AfterHmac, TargetWitness.DeltaHmac,
                     ContentBinding.ExpectedMarkerHmac, ContentBinding.ObservedMarkerHmac,
                     UiWitness.ProcessIdentityHmac, UiWitness.ControlIdentityHmac
                 })
        {
            if (hmac is not null && !AcceptanceFingerprint.IsFingerprint(hmac))
            {
                throw new InvalidDataException("Acceptance run record contains an invalid session HMAC.");
            }
        }
        if (ContentBinding.FixtureSha256 is not null &&
            !AcceptanceCandidateIdentity.IsSha256(ContentBinding.FixtureSha256))
        {
            throw new InvalidDataException("Acceptance run record contains an invalid fixture SHA-256.");
        }
        if (Outcome.GateStatus == "pass")
        {
            ValidatePassAuthority();
        }
    }

    private void ValidatePassAuthority()
    {
        var telemetry = Handy.Telemetry;
        var common = telemetry.ChannelAuthenticated && Handy.RejectedEventReasons.Count == 0 &&
                     Hotkey.PhysicalKeypress && telemetry.TriggerOrigin == "global_shortcut" &&
                     Hotkey.TriggerOrigin == telemetry.TriggerOrigin &&
                     telemetry.GlobalShortcutCallbackCount == 1 && telemetry.RecordingStartedCount == 1 &&
                     Hotkey.CallbackCount == 1 && Hotkey.RecordingSessionCount == 1 &&
                     !telemetry.RepeatDetected && !Hotkey.RepeatDetected &&
                     telemetry.RecordingSessionId.HasValue && telemetry.SelectedDeviceHmac is not null &&
                     telemetry.SampleRate >= 8000 && telemetry.Channels >= 1 && telemetry.CapturedSamples > 0 &&
                     telemetry.AudioDurationMilliseconds > 0 && telemetry.ZeroSample == false &&
                     telemetry.AsrSuccess == true && telemetry.AsrChars > 0 && telemetry.AsrHmac is not null &&
                     !Hotkey.SystemMenuObserved && Focus.Unchanged &&
                     Focus.ForegroundTrace.All(item => item.TargetForeground) && !Insertion.LateDeltaObserved &&
                     ContentBinding.Lane == "physical_marker" && ContentBinding.MarkerMatched &&
                     telemetry.ContentLane == "physical_marker" && telemetry.MarkerMatched == true &&
                     Same(ContentBinding.ObservedMarkerHmac, telemetry.MarkerHmac) &&
                     TargetWitness.ProcessIdentityHmac is not null && TargetWitness.ControlIdentityHmac is not null &&
                     TargetWitness.ObjectiveReadback && TargetWitness.BeforeHmac is not null &&
                     TargetWitness.AfterHmac is not null;
        if (!common)
        {
            throw new InvalidDataException("PASS lacks authoritative physical Handy/focus/audio/ASR evidence.");
        }

        if (telemetry.Mode == "transcribe")
        {
            if (Request.BridgeRequestCount != 0 || Request.BridgeTerminalCount != 0 ||
                telemetry.PostprocessRequestId is not null || telemetry.PostprocessSuccess is not null ||
                telemetry.PostprocessSourceHmac is not null || telemetry.PostprocessResultHmac is not null ||
                telemetry.PostprocessErrorCode is not null || telemetry.FallbackUsed is not null ||
                telemetry.PostprocessRequestCount != 0 || Hotkey.RequestCount != 0 ||
                telemetry.PasteAttemptCount != 1 || telemetry.PasteCompletionCount != 1 ||
                Insertion.LogicalInsertionCount != 1 ||
                TargetWitness.LogicalInsertionCount != 1 || !TargetWitness.ObjectiveReadback ||
                !Same(telemetry.AsrHmac, telemetry.PasteResultHmac, Insertion.InsertedDeltaHmac,
                    TargetWitness.DeltaHmac))
            {
                throw new InvalidDataException("Ordinary PASS lacks the ASR-to-paste-to-Probe chain.");
            }
            return;
        }

        if (telemetry.Mode != "transcribe_with_post_process")
        {
            throw new InvalidDataException("Translated PASS lacks the translated Handy mode authority.");
        }

        if (Outcome.Status == "success")
        {
            if (Fault.FaultId != AcceptanceFaultIds.None || Request.BridgeRequestCount != 1 ||
                Request.BridgeTerminalCount != 1 ||
                telemetry.PostprocessRequestCount != 1 || Hotkey.RequestCount != 1 ||
                telemetry.PostprocessRequestId != Request.RequestId ||
                telemetry.PostprocessSuccess != true || telemetry.FallbackUsed != false ||
                telemetry.PasteAttemptCount != 1 || telemetry.PasteCompletionCount != 1 ||
                Insertion.LogicalInsertionCount != 1 || TargetWitness.LogicalInsertionCount != 1 ||
                !TargetWitness.ObjectiveReadback ||
                !Same(telemetry.AsrHmac, telemetry.PostprocessSourceHmac, Request.SourceHmac) ||
                !Same(Request.BridgeResultHmac, telemetry.PostprocessResultHmac,
                    telemetry.PasteResultHmac, Insertion.InsertedDeltaHmac, TargetWitness.DeltaHmac))
            {
                throw new InvalidDataException("Translated PASS lacks the ASR-to-Bridge-to-paste-to-Probe chain.");
            }
            if (Route.ProviderId == "google_translate_web" &&
                (!Same(Request.SourceSha256, Request.SourceReadbackSha256) ||
                 !Same(Request.BridgeResultSha256, Request.PageResultSha256, Request.WitnessResultSha256) ||
                 Request.TargetMutationObserved != true || Route.InputStrategy != "browser_input"))
            {
                throw new InvalidDataException("Google Web PASS lacks strict browser provenance.");
            }
            return;
        }

        if (Fault.FaultId == AcceptanceFaultIds.None || Request.BridgeRequestCount != 1 ||
            Request.BridgeTerminalCount != 1 || telemetry.PostprocessRequestId != Request.RequestId ||
            telemetry.PostprocessRequestCount != 1 || Hotkey.RequestCount != 1 ||
            telemetry.PostprocessSuccess != false || telemetry.PostprocessErrorCode != Outcome.ErrorCode ||
            Outcome.ErrorCode != AcceptanceFaultIds.ExpectedErrorCode(Fault.FaultId) ||
            telemetry.FallbackUsed != false || telemetry.PasteAttemptCount != 0 ||
            telemetry.PasteCompletionCount != 0 || Insertion.LogicalInsertionCount != 0 ||
            TargetWitness.LogicalInsertionCount != 0 ||
            !Same(TargetWitness.BeforeHmac, TargetWitness.AfterHmac) ||
            !TargetWitness.OwnerConfirmationSupplementary ||
            Insertion.InsertedDeltaHmac is not null || Insertion.ObservationWindowMs < 20000 ||
            telemetry.NotificationEventCount != 1 || telemetry.RecoveryEventCount != 1 ||
            telemetry.NotificationErrorCode != Outcome.ErrorCode ||
            !Same(telemetry.AsrHmac, telemetry.PostprocessSourceHmac, telemetry.RecoverySourceHmac) ||
            !Fault.AcceptanceMode || !Fault.ExpiredAfterCase ||
            !UiWitness.NotificationEmitted || !UiWitness.RecoveryStateCreated ||
            !UiWitness.NotificationUiObserved || !UiWitness.RecoveryControlObserved ||
            UiWitness.ProcessIdentityHmac is null || UiWitness.ControlIdentityHmac is null ||
            string.IsNullOrWhiteSpace(UiWitness.Category) || !UiWitness.Visible || !UiWitness.Enabled ||
            UiWitness.ErrorCode != Outcome.ErrorCode || UiWitness.ObservedMonotonicMilliseconds is null ||
            UiWitness.OwnerActionMonotonicMilliseconds is null ||
            UiWitness.ObservedMonotonicMilliseconds > UiWitness.OwnerActionMonotonicMilliseconds)
        {
            throw new InvalidDataException("Fail-closed PASS lacks authoritative no-paste/notification/recovery evidence.");
        }
    }

    private static bool Same(params string?[] values) =>
        values.Length > 1 && values.All(value => value is not null) &&
        values.Skip(1).All(value => string.Equals(values[0], value, StringComparison.Ordinal));
}
