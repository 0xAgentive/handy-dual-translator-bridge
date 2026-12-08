using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public static class AcceptanceFaultIds
{
    public const string None = "none";
    public const string WebDisabled = "accept.web_disabled";
    public const string WebTimeout = "accept.web_timeout";
    public const string WebEmptyResult = "accept.web_empty_result";
    public const string LocalUnavailable = "accept.local_unavailable";
    public const string NativeDisconnect = "accept.native_disconnect";
    public const string CancelThenLateResult = "accept.cancel_then_late_result";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        None,
        WebDisabled,
        WebTimeout,
        WebEmptyResult,
        LocalUnavailable,
        NativeDisconnect,
        CancelThenLateResult
    };

    public static string? ExpectedErrorCode(string faultId) => faultId switch
    {
        None => null,
        WebDisabled => "WEB_PROVIDER_DISABLED",
        WebTimeout => "TRANSLATION_TIMEOUT",
        WebEmptyResult => "TRANSLATION_EMPTY_RESULT",
        LocalUnavailable => "LOCAL_LANGUAGE_PAIR_UNAVAILABLE",
        NativeDisconnect => "EXTENSION_NOT_CONNECTED",
        CancelThenLateResult => "TRANSLATION_CANCELLED",
        _ => throw new InvalidDataException("Unknown acceptance fault id.")
    };
}

public sealed record AcceptanceSessionHandle(
    Guid SessionId,
    string Token,
    string FingerprintKey,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string OperatorId);

public sealed record AcceptanceCaseSnapshot(
    Guid SessionId,
    string CaseId,
    string ExpectedProviderId,
    string FaultId,
    DateTimeOffset StartedAtUtc,
    IReadOnlyList<AcceptanceRequestMetadata> Requests,
    IReadOnlyList<AcceptanceTerminalMetadata> Terminals,
    bool FaultExpiredAfterCase,
    IReadOnlyList<HandyAcceptanceEvent> HandyEvents,
    bool HandyChannelAuthenticated,
    IReadOnlyList<string> RejectedHandyEvents);

public sealed class AcceptanceRuntime : IAcceptanceRuntime
{
    private readonly object _sync = new();
    private ActiveSession? _session;
    private ActiveCase? _case;

    public event EventHandler? CaseUpdated;

    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                ExpireIfRequired();
                return _session is not null;
            }
        }
    }

    public AcceptanceSessionHandle BeginSession(TimeSpan lifetime)
    {
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromHours(4))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance session lifetime must be within four hours.");
        }

        lock (_sync)
        {
            ExpireIfRequired();
            if (_session is not null)
            {
                throw new BridgeException("CONFIGURATION_INVALID", "An acceptance session is already active.");
            }

            var now = DateTimeOffset.UtcNow;
            var handle = new AcceptanceSessionHandle(
                Guid.NewGuid(),
                GenerateToken(),
                GenerateToken(),
                now,
                now.Add(lifetime),
                "owner-local-operator");
            _session = new ActiveSession(handle);
            return handle;
        }
    }

    public void BeginCase(
        Guid sessionId,
        string token,
        string caseId,
        string expectedProviderId,
        string faultId = AcceptanceFaultIds.None)
    {
        ValidateCaseId(caseId);
        if (!TranslationProviders.IsProviderId(expectedProviderId) && expectedProviderId != "ordinary_handy")
        {
            throw new BridgeException("INVALID_REQUEST", "Acceptance case provider is invalid.");
        }
        if (!AcceptanceFaultIds.All.Contains(faultId))
        {
            throw new BridgeException("INVALID_REQUEST", "Acceptance fault id is invalid.");
        }

        lock (_sync)
        {
            var session = RequireSession(sessionId, token);
            if (_case is not null)
            {
                throw new BridgeException("CONFIGURATION_INVALID", "An acceptance case is already active.");
            }
            if (session.IntegrityFailureReasons.Count > 0)
            {
                throw new BridgeException(
                    "CONFIGURATION_INVALID",
                    "The acceptance session contains a rejected Handy event and cannot continue.");
            }
            _case = new ActiveCase(
                session.Handle.SessionId,
                caseId,
                expectedProviderId,
                faultId,
                DateTimeOffset.UtcNow);
        }
        OnCaseUpdated();
    }

    public AcceptanceCaseSnapshot CompleteCase(Guid sessionId, string token)
    {
        AcceptanceCaseSnapshot snapshot;
        lock (_sync)
        {
            _ = RequireSession(sessionId, token);
            var current = _case ?? throw new BridgeException("CONFIGURATION_INVALID", "No acceptance case is active.");
            snapshot = current.Snapshot(faultExpiredAfterCase: true, _session!.HandyChannelAuthenticated);
            _case = null;
        }
        OnCaseUpdated();
        return snapshot;
    }

    public AcceptanceCaseSnapshot? SnapshotCase()
    {
        lock (_sync)
        {
            ExpireIfRequired();
            return _case?.Snapshot(faultExpiredAfterCase: false, _session?.HandyChannelAuthenticated == true);
        }
    }

    public void EndSession(Guid sessionId, string token)
    {
        lock (_sync)
        {
            _ = RequireSession(sessionId, token);
            _case = null;
            _session = null;
        }
        OnCaseUpdated();
    }

    public async ValueTask<TranslationOutcome?> TryInjectFaultAsync(
        AcceptanceFaultRequest request,
        CancellationToken cancellationToken)
    {
        string faultId;
        lock (_sync)
        {
            ExpireIfRequired();
            if (_session is null || _case is null || _case.FaultId == AcceptanceFaultIds.None)
            {
                return null;
            }
            faultId = _case.FaultId;
        }

        switch (faultId)
        {
            case AcceptanceFaultIds.WebDisabled:
                return TranslationOutcome.Error("WEB_PROVIDER_DISABLED", false, TimeSpan.Zero);
            case AcceptanceFaultIds.WebTimeout:
                await Task.Delay(TimeSpan.FromMilliseconds(850), cancellationToken).ConfigureAwait(false);
                return TranslationOutcome.Error("TRANSLATION_TIMEOUT", true, TimeSpan.FromMilliseconds(850));
            case AcceptanceFaultIds.WebEmptyResult:
                return TranslationOutcome.Error("TRANSLATION_EMPTY_RESULT", true, TimeSpan.Zero);
            case AcceptanceFaultIds.LocalUnavailable:
                return TranslationOutcome.Error("LOCAL_LANGUAGE_PAIR_UNAVAILABLE", false, TimeSpan.Zero);
            case AcceptanceFaultIds.NativeDisconnect:
                return TranslationOutcome.Error("EXTENSION_NOT_CONNECTED", true, TimeSpan.Zero);
            case AcceptanceFaultIds.CancelThenLateResult:
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
                return TranslationOutcome.Error("TRANSLATION_CANCELLED", false, TimeSpan.FromMilliseconds(250));
            default:
                throw new BridgeException("INVALID_REQUEST", "Acceptance fault id is not implemented.");
        }
    }

    public string? ComputeFingerprint(string value)
    {
        lock (_sync)
        {
            ExpireIfRequired();
            return _session is null ? null : AcceptanceFingerprint.Compute(_session.Handle.FingerprintKey, value);
        }
    }

    public void SetHandyChannelAuthenticated(Guid sessionId, string token)
    {
        lock (_sync)
        {
            var session = RequireSession(sessionId, token);
            session.HandyChannelAuthenticated = true;
        }
        OnCaseUpdated();
    }

    public void ObserveHandyEvent(Guid sessionId, string token, HandyAcceptanceEvent value)
    {
        lock (_sync)
        {
            var session = RequireSession(sessionId, token);
            var current = _case ?? throw new InvalidDataException("Late Handy acceptance event has no active case.");
            value.Validate();
            if (!session.HandyChannelAuthenticated || value.SessionId != sessionId ||
                !string.Equals(value.CaseId, current.CaseId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Handy acceptance event does not match the authenticated active case.");
            }
            if (!session.EventIds.Add(value.EventId))
            {
                throw new InvalidDataException("Duplicate Handy acceptance event id was rejected.");
            }
            ValidateHandyEventOrder(current, value);
            current.HandyEvents.Add(value);
        }
        OnCaseUpdated();
    }

    public void RecordRejectedHandyEvent(Guid sessionId, string token, string reasonCode)
    {
        if (string.IsNullOrWhiteSpace(reasonCode) || reasonCode.Length > 96 ||
            reasonCode.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')))
        {
            throw new InvalidDataException("Handy acceptance rejection reason is invalid.");
        }
        lock (_sync)
        {
            var session = RequireSession(sessionId, token);
            session.IntegrityFailureReasons.Add(reasonCode);
            if (_case is not null)
            {
                _case.RejectedHandyEvents.Add(reasonCode);
            }
        }
        OnCaseUpdated();
    }

    public void ObserveRequest(AcceptanceRequestMetadata request)
    {
        lock (_sync)
        {
            ExpireIfRequired();
            _case?.Requests.Add(request);
        }
        OnCaseUpdated();
    }

    public void ObserveTerminal(AcceptanceTerminalMetadata terminal)
    {
        lock (_sync)
        {
            ExpireIfRequired();
            _case?.Terminals.Add(terminal);
        }
        OnCaseUpdated();
    }

    private ActiveSession RequireSession(Guid sessionId, string token)
    {
        ExpireIfRequired();
        var session = _session ?? throw new BridgeException("BRIDGE_AUTH_FAILED", "Acceptance session is not active.");
        if (session.Handle.SessionId != sessionId || !FixedTimeEquals(session.Handle.Token, token))
        {
            throw new BridgeException("BRIDGE_AUTH_FAILED", "Acceptance session token is invalid.");
        }
        return session;
    }

    private void ExpireIfRequired()
    {
        if (_session is not null && DateTimeOffset.UtcNow >= _session.Handle.ExpiresAtUtc)
        {
            _case = null;
            _session = null;
        }
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        try
        {
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(a);
            CryptographicOperations.ZeroMemory(b);
        }
    }

    private static void ValidateCaseId(string caseId)
    {
        if (caseId.Length is < 3 or > 96 ||
            !char.IsAsciiLetterOrDigit(caseId[0]) ||
            caseId.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')))
        {
            throw new BridgeException("INVALID_REQUEST", "Acceptance case id is invalid.");
        }
    }

    private void OnCaseUpdated() => CaseUpdated?.Invoke(this, EventArgs.Empty);

    private sealed class ActiveSession
    {
        public ActiveSession(AcceptanceSessionHandle handle) => Handle = handle;
        public AcceptanceSessionHandle Handle { get; }
        public bool HandyChannelAuthenticated { get; set; }
        public HashSet<Guid> EventIds { get; } = [];
        public List<string> IntegrityFailureReasons { get; } = [];
    }

    private sealed class ActiveCase
    {
        public ActiveCase(Guid sessionId, string caseId, string expectedProviderId, string faultId, DateTimeOffset startedAtUtc)
        {
            SessionId = sessionId;
            CaseId = caseId;
            ExpectedProviderId = expectedProviderId;
            FaultId = faultId;
            StartedAtUtc = startedAtUtc;
        }

        public Guid SessionId { get; }
        public string CaseId { get; }
        public string ExpectedProviderId { get; }
        public string FaultId { get; }
        public DateTimeOffset StartedAtUtc { get; }
        public List<AcceptanceRequestMetadata> Requests { get; } = [];
        public List<AcceptanceTerminalMetadata> Terminals { get; } = [];
        public List<HandyAcceptanceEvent> HandyEvents { get; } = [];
        public List<string> RejectedHandyEvents { get; } = [];

        public AcceptanceCaseSnapshot Snapshot(bool faultExpiredAfterCase, bool handyChannelAuthenticated) => new(
            SessionId,
            CaseId,
            ExpectedProviderId,
            FaultId,
            StartedAtUtc,
            Requests.ToArray(),
            Terminals.ToArray(),
            faultExpiredAfterCase,
            HandyEvents.ToArray(),
            handyChannelAuthenticated,
            RejectedHandyEvents.ToArray());
    }


    private static void ValidateHandyEventOrder(ActiveCase current, HandyAcceptanceEvent value)
    {
        var events = current.HandyEvents;
        if (events.Count > 0 && value.MonotonicMilliseconds < events[^1].MonotonicMilliseconds)
        {
            throw new InvalidDataException("Handy acceptance event monotonic time regressed.");
        }

        if (value.Type != HandyAcceptanceEventTypes.GlobalShortcutCallback &&
            events.Any(item => item.Type == value.Type))
        {
            throw new InvalidDataException($"Duplicate Handy acceptance event type '{value.Type}' was rejected.");
        }

        if (value.RecordingSessionId is { } recordingId && events
            .Where(item => item.RecordingSessionId.HasValue)
            .Any(item => item.RecordingSessionId != recordingId))
        {
            throw new InvalidDataException("Handy acceptance event recording session changed during the case.");
        }

        bool Has(string type) => events.Any(item => item.Type == type);
        HandyAcceptanceEvent Get(string type) => events.Single(item => item.Type == type);
        switch (value.Type)
        {
            case HandyAcceptanceEventTypes.GlobalShortcutCallback when Has(HandyAcceptanceEventTypes.AudioCaptureCompleted):
                throw new InvalidDataException("Handy global-shortcut callback arrived after audio completion.");
            case HandyAcceptanceEventTypes.RecordingStarted
                when value.Payload["trigger_origin"]?.GetValue<string>() == "global_shortcut" &&
                     !Has(HandyAcceptanceEventTypes.GlobalShortcutCallback):
                throw new InvalidDataException("Handy global-shortcut recording has no actual callback event.");
            case HandyAcceptanceEventTypes.RecordingStarted
                when value.Payload["trigger_origin"]?.GetValue<string>() != "global_shortcut" &&
                     Has(HandyAcceptanceEventTypes.GlobalShortcutCallback):
                throw new InvalidDataException("Non-shortcut recording is mixed with global-shortcut evidence.");
            case HandyAcceptanceEventTypes.AudioCaptureCompleted when !Has(HandyAcceptanceEventTypes.RecordingStarted):
                throw new InvalidDataException("Handy audio completed without recording start.");
            case HandyAcceptanceEventTypes.AsrCompleted when !Has(HandyAcceptanceEventTypes.AudioCaptureCompleted):
                throw new InvalidDataException("Handy ASR completed without audio completion.");
            case HandyAcceptanceEventTypes.PostprocessRequestStarted when !Has(HandyAcceptanceEventTypes.AsrCompleted):
                throw new InvalidDataException("Handy post-process request started without successful ASR.");
            case HandyAcceptanceEventTypes.PostprocessTerminal when !Has(HandyAcceptanceEventTypes.PostprocessRequestStarted):
                throw new InvalidDataException("Handy post-process terminal has no request start.");
            case HandyAcceptanceEventTypes.PasteAttempted when !Has(HandyAcceptanceEventTypes.AsrCompleted):
                throw new InvalidDataException("Handy paste was attempted before ASR completion.");
            case HandyAcceptanceEventTypes.PasteCompleted when !Has(HandyAcceptanceEventTypes.PasteAttempted):
                throw new InvalidDataException("Handy paste completed without a paste attempt.");
            case HandyAcceptanceEventTypes.NotificationEmitted when !Has(HandyAcceptanceEventTypes.PostprocessTerminal):
                throw new InvalidDataException("Handy failure notification has no terminal post-process event.");
            case HandyAcceptanceEventTypes.RecoveryStateCreated when !Has(HandyAcceptanceEventTypes.NotificationEmitted):
                throw new InvalidDataException("Handy recovery became available before its notification.");
        }

        if (value.Type == HandyAcceptanceEventTypes.PostprocessRequestStarted)
        {
            var asr = Get(HandyAcceptanceEventTypes.AsrCompleted);
            if (asr.Payload["success"]?.GetValue<bool>() != true ||
                asr.Payload["transcript_hmac"]?.GetValue<string>() != value.Payload["source_hmac"]?.GetValue<string>())
            {
                throw new InvalidDataException("Handy ASR and post-process source HMACs do not correlate.");
            }
        }
        else if (value.Type == HandyAcceptanceEventTypes.RecordingStarted &&
                 value.Payload["trigger_origin"]?.GetValue<string>() == "global_shortcut")
        {
            var callback = events.Last(item => item.Type == HandyAcceptanceEventTypes.GlobalShortcutCallback);
            if (callback.Payload["binding_canonical"]?.GetValue<string>() !=
                    value.Payload["binding_canonical"]?.GetValue<string>() ||
                callback.Payload["callback_sequence"]?.GetValue<int>() !=
                    value.Payload["callback_sequence"]?.GetValue<int>())
            {
                throw new InvalidDataException("Handy recording does not bind the actual global-shortcut callback.");
            }
        }
        else if (value.Type == HandyAcceptanceEventTypes.PostprocessTerminal)
        {
            var start = Get(HandyAcceptanceEventTypes.PostprocessRequestStarted);
            if (start.Payload["request_id"]?.GetValue<string>() != value.Payload["request_id"]?.GetValue<string>())
            {
                throw new InvalidDataException("Handy post-process request identity changed at terminal.");
            }
        }
        else if (value.Type is HandyAcceptanceEventTypes.PasteAttempted or HandyAcceptanceEventTypes.PasteCompleted)
        {
            var mode = Get(HandyAcceptanceEventTypes.RecordingStarted).Payload["mode"]?.GetValue<string>();
            if (mode == "transcribe_with_post_process" && !Has(HandyAcceptanceEventTypes.PostprocessTerminal))
            {
                throw new InvalidDataException("Handy translated paste was attempted before the post-process terminal.");
            }
            if (mode == "transcribe" && Has(HandyAcceptanceEventTypes.PostprocessRequestStarted))
            {
                throw new InvalidDataException("Handy ordinary paste unexpectedly contains a post-process lifecycle.");
            }
            var expected = mode == "transcribe_with_post_process"
                ? Get(HandyAcceptanceEventTypes.PostprocessTerminal).Payload["result_hmac"]?.GetValue<string>()
                : Get(HandyAcceptanceEventTypes.AsrCompleted).Payload["transcript_hmac"]?.GetValue<string>();
            if (expected is null || expected != value.Payload["result_hmac"]?.GetValue<string>() ||
                mode != value.Payload["mode"]?.GetValue<string>())
            {
                throw new InvalidDataException("Handy paste result does not correlate with its owning result.");
            }
            if (value.Type == HandyAcceptanceEventTypes.PasteCompleted)
            {
                var attempt = Get(HandyAcceptanceEventTypes.PasteAttempted);
                foreach (var key in new[] { "mode", "result_hmac", "result_chars", "paste_method_id", "insertion_sequence" })
                {
                    if (!JsonNode.DeepEquals(attempt.Payload[key], value.Payload[key]))
                    {
                        throw new InvalidDataException("Handy paste attempt and completion metadata differ.");
                    }
                }
            }
        }
        else if (value.Type == HandyAcceptanceEventTypes.NotificationEmitted)
        {
            var terminal = Get(HandyAcceptanceEventTypes.PostprocessTerminal);
            if (terminal.Payload["success"]?.GetValue<bool>() != false ||
                terminal.Payload["error_code"]?.GetValue<string>() != value.Payload["error_code"]?.GetValue<string>())
            {
                throw new InvalidDataException("Handy notification does not correlate with its failure terminal.");
            }
        }
        else if (value.Type == HandyAcceptanceEventTypes.RecoveryStateCreated)
        {
            var asr = Get(HandyAcceptanceEventTypes.AsrCompleted);
            if (asr.Payload["transcript_hmac"]?.GetValue<string>() != value.Payload["source_hmac"]?.GetValue<string>())
            {
                throw new InvalidDataException("Handy recovery does not correlate with the ASR source.");
            }
        }
    }
}
