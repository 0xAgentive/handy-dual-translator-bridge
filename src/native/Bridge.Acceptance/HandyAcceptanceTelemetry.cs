using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public static class AcceptanceFingerprint
{
    public const string Algorithm = "hmac-sha256-session-v2";

    public static string Compute(string base64UrlKey, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(base64UrlKey);
        ArgumentNullException.ThrowIfNull(value);
        var key = DecodeKey(base64UrlKey);
        var normalized = Encoding.UTF8.GetBytes(Normalize(value));
        try
        {
            return Convert.ToHexString(HMACSHA256.HashData(key, normalized)).ToLowerInvariant();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(normalized);
        }
    }

    public static string Normalize(string value) =>
        value.Normalize(NormalizationForm.FormC)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

    public static bool IsFingerprint(string? value) =>
        value is { Length: 64 } &&
        value.All(character => char.IsAsciiHexDigit(character) && !char.IsUpper(character));

    private static byte[] DecodeKey(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(padded);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Acceptance fingerprint key is invalid.", ex);
        }
        if (decoded.Length != 32)
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw new InvalidDataException("Acceptance fingerprint key must contain 256 bits.");
        }
        return decoded;
    }
}

public static class HandyAcceptanceEventTypes
{
    public const string GlobalShortcutCallback = "global_shortcut_callback";
    public const string RecordingStarted = "recording_started";
    public const string AudioCaptureCompleted = "audio_capture_completed";
    public const string AsrCompleted = "asr_completed";
    public const string PostprocessRequestStarted = "postprocess_request_started";
    public const string PostprocessTerminal = "postprocess_terminal";
    public const string PasteAttempted = "paste_attempted";
    public const string PasteCompleted = "paste_completed";
    public const string NotificationEmitted = "notification_emitted";
    public const string RecoveryStateCreated = "recovery_state_created";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        GlobalShortcutCallback,
        RecordingStarted,
        AudioCaptureCompleted,
        AsrCompleted,
        PostprocessRequestStarted,
        PostprocessTerminal,
        PasteAttempted,
        PasteCompleted,
        NotificationEmitted,
        RecoveryStateCreated
    };
}

public sealed record HandyAcceptanceEvent
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false
    };

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> PayloadKeys =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            [HandyAcceptanceEventTypes.GlobalShortcutCallback] = Keys(
                "binding_canonical", "callback_sequence", "callbacks_in_window"),
            [HandyAcceptanceEventTypes.RecordingStarted] = Keys(
                "trigger_origin", "binding_canonical", "mode", "selected_device_hmac", "sample_rate", "channels",
                "recording_sequence", "callback_sequence"),
            [HandyAcceptanceEventTypes.AudioCaptureCompleted] = Keys(
                "captured_samples", "duration_ms", "zero_sample", "stop_reason"),
            [HandyAcceptanceEventTypes.AsrCompleted] = Keys(
                "transcript_hmac", "chars", "model_id", "model_version", "success", "error_code",
                "content_lane", "marker_hmac", "marker_matched"),
            [HandyAcceptanceEventTypes.PostprocessRequestStarted] = Keys(
                "request_id", "source_hmac", "model_id", "provider_id"),
            [HandyAcceptanceEventTypes.PostprocessTerminal] = Keys(
                "request_id", "success", "error_code", "result_hmac", "result_chars", "fallback_used"),
            [HandyAcceptanceEventTypes.PasteAttempted] = Keys(
                "mode", "result_hmac", "result_chars", "paste_method_id", "insertion_sequence"),
            [HandyAcceptanceEventTypes.PasteCompleted] = Keys(
                "mode", "result_hmac", "result_chars", "paste_method_id", "insertion_sequence"),
            [HandyAcceptanceEventTypes.NotificationEmitted] = Keys(
                "category", "error_code", "channel_id"),
            [HandyAcceptanceEventTypes.RecoveryStateCreated] = Keys(
                "action_id", "expires_monotonic_ms", "source_hmac")
        };

    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; init; } = "2.0";

    [JsonPropertyName("session_id")]
    public required Guid SessionId { get; init; }

    [JsonPropertyName("case_id")]
    public required string CaseId { get; init; }

    [JsonPropertyName("event_id")]
    public required Guid EventId { get; init; }

    [JsonPropertyName("recording_session_id")]
    public Guid? RecordingSessionId { get; init; }

    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("monotonic_ms")]
    public required long MonotonicMilliseconds { get; init; }

    [JsonPropertyName("payload")]
    public JsonObject Payload { get; init; } = new();

    public static HandyAcceptanceEvent Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > AcceptanceProtocol.MaxMessageBytes)
        {
            throw new InvalidDataException("Handy acceptance event exceeds the size limit.");
        }
        RejectDuplicateFields(json);
        var value = JsonSerializer.Deserialize<HandyAcceptanceEvent>(json, JsonOptions)
                    ?? throw new InvalidDataException("Handy acceptance event is empty.");
        value.Validate();
        return value;
    }

    public void Validate()
    {
        if (SchemaVersion != "2.0" || SessionId == Guid.Empty || EventId == Guid.Empty ||
            MonotonicMilliseconds < 0 || !IsCaseId(CaseId) ||
            !PayloadKeys.TryGetValue(Type, out var keys) || Payload.Count != keys.Count ||
            Payload.Any(pair => !keys.Contains(pair.Key)))
        {
            throw new InvalidDataException("Handy acceptance event envelope is invalid.");
        }

        var requiresRecording = Type is HandyAcceptanceEventTypes.RecordingStarted or
            HandyAcceptanceEventTypes.AudioCaptureCompleted or HandyAcceptanceEventTypes.AsrCompleted or
            HandyAcceptanceEventTypes.PostprocessRequestStarted or HandyAcceptanceEventTypes.PostprocessTerminal or
            HandyAcceptanceEventTypes.PasteAttempted or HandyAcceptanceEventTypes.PasteCompleted;
        if (requiresRecording != RecordingSessionId.HasValue || RecordingSessionId == Guid.Empty)
        {
            throw new InvalidDataException("Handy acceptance recording session binding is invalid.");
        }

        ValidatePayload();
        var serialized = Payload.ToJsonString();
        foreach (var forbidden in new[]
                 {
                     "source_text", "transcript_text", "translated_text", "result_text", "audio_bytes",
                     "window_title", "clipboard", "session_token", "fingerprint_key"
                 })
        {
            if (serialized.Contains($"\"{forbidden}\"", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Handy acceptance payload contains forbidden field '{forbidden}'.");
            }
        }
    }

    private void ValidatePayload()
    {
        switch (Type)
        {
            case HandyAcceptanceEventTypes.GlobalShortcutCallback:
                RequireIdentifier("binding_canonical", 64);
                RequireInt("callback_sequence", 1, 16);
                RequireInt("callbacks_in_window", 1, 16);
                break;
            case HandyAcceptanceEventTypes.RecordingStarted:
                RequireEnum("trigger_origin", "global_shortcut", "cli", "ipc", "ui", "unknown");
                RequireIdentifier("binding_canonical", 64);
                RequireEnum("mode", "transcribe", "transcribe_with_post_process");
                RequireHmac("selected_device_hmac");
                RequireInt("sample_rate", 8_000, 384_000);
                RequireInt("channels", 1, 16);
                RequireInt("recording_sequence", 1, 16);
                RequireInt("callback_sequence", 0, 16);
                break;
            case HandyAcceptanceEventTypes.AudioCaptureCompleted:
                var samples = RequireLong("captured_samples", 0, int.MaxValue * 16L);
                var duration = RequireInt("duration_ms", 0, 4 * 60 * 60 * 1000);
                var zeroSample = RequireBool("zero_sample");
                if (zeroSample != (samples == 0) || (samples > 0 && duration == 0))
                {
                    throw new InvalidDataException("Handy audio capture metrics are internally inconsistent.");
                }
                RequireIdentifier("stop_reason", 64);
                break;
            case HandyAcceptanceEventTypes.AsrCompleted:
                var transcriptHmac = OptionalString("transcript_hmac");
                if (transcriptHmac is not null && !AcceptanceFingerprint.IsFingerprint(transcriptHmac))
                {
                    throw new InvalidDataException("Handy ASR transcript HMAC is invalid.");
                }
                var chars = RequireInt("chars", 0, 12_000);
                RequireIdentifier("model_id", 128);
                RequireIdentifier("model_version", 128);
                var asrSuccess = RequireBool("success");
                var asrError = OptionalString("error_code");
                if (asrError is not null)
                {
                    OptionalIdentifier("error_code", 64);
                }
                if (asrSuccess != (transcriptHmac is not null && chars > 0 && asrError is null))
                {
                    throw new InvalidDataException("Handy ASR terminal fields are internally inconsistent.");
                }
                RequireEnum("content_lane", "physical_marker", "deterministic_fixture", "unbound");
                var markerHmac = OptionalString("marker_hmac");
                if (markerHmac is not null && !AcceptanceFingerprint.IsFingerprint(markerHmac))
                {
                    throw new InvalidDataException("Handy ASR marker HMAC is invalid.");
                }
                var markerMatched = RequireBool("marker_matched");
                if (markerMatched != (markerHmac is not null))
                {
                    throw new InvalidDataException("Handy ASR marker evidence is internally inconsistent.");
                }
                break;
            case HandyAcceptanceEventTypes.PostprocessRequestStarted:
                RequireGuid("request_id");
                RequireHmac("source_hmac");
                RequireIdentifier("model_id", 128);
                RequireIdentifier("provider_id", 128);
                break;
            case HandyAcceptanceEventTypes.PostprocessTerminal:
                RequireGuid("request_id");
                var postSuccess = RequireBool("success");
                var postError = OptionalString("error_code");
                if (postError is not null)
                {
                    OptionalIdentifier("error_code", 64);
                }
                var resultHmac = OptionalString("result_hmac");
                if (resultHmac is not null && !AcceptanceFingerprint.IsFingerprint(resultHmac))
                {
                    throw new InvalidDataException("Handy post-process result HMAC is invalid.");
                }
                var resultChars = OptionalInt("result_chars", 0, 50_000);
                if (postSuccess != (postError is null && resultHmac is not null && resultChars > 0))
                {
                    throw new InvalidDataException("Handy post-process terminal fields are internally inconsistent.");
                }
                if (RequireBool("fallback_used"))
                {
                    throw new InvalidDataException("Handy acceptance telemetry reported forbidden fallback.");
                }
                break;
            case HandyAcceptanceEventTypes.PasteAttempted:
            case HandyAcceptanceEventTypes.PasteCompleted:
                RequireEnum("mode", "transcribe", "transcribe_with_post_process");
                RequireHmac("result_hmac");
                RequireInt("result_chars", 1, 50_000);
                RequireIdentifier("paste_method_id", 64);
                RequireInt("insertion_sequence", 1, 4);
                break;
            case HandyAcceptanceEventTypes.NotificationEmitted:
                RequireIdentifier("category", 64);
                RequireIdentifier("error_code", 64);
                RequireIdentifier("channel_id", 64);
                break;
            case HandyAcceptanceEventTypes.RecoveryStateCreated:
                RequireIdentifier("action_id", 64);
                if (RequireLong("expires_monotonic_ms", 1, long.MaxValue) <= MonotonicMilliseconds)
                {
                    throw new InvalidDataException("Handy recovery expiry is not in the future.");
                }
                RequireHmac("source_hmac");
                break;
        }
    }

    private string RequireString(string key) =>
        Payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed) && parsed is not null
            ? parsed
            : throw new InvalidDataException($"Handy acceptance field '{key}' must be a string.");

    private string? OptionalString(string key) =>
        Payload[key] is null
            ? null
            : Payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed)
                ? parsed
                : throw new InvalidDataException($"Handy acceptance field '{key}' must be string or null.");

    private void RequireHmac(string key)
    {
        if (!AcceptanceFingerprint.IsFingerprint(RequireString(key)))
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' is not a session HMAC.");
        }
    }

    private void OptionalHmac(string key)
    {
        var value = OptionalString(key);
        if (value is not null && !AcceptanceFingerprint.IsFingerprint(value))
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' is not a session HMAC.");
        }
    }

    private void RequireIdentifier(string key, int maxLength)
    {
        var value = RequireString(key);
        if (value.Length is < 1 || value.Length > maxLength ||
            value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '+' or ':' or '/')))
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' is not a safe identifier.");
        }
    }

    private void OptionalIdentifier(string key, int maxLength)
    {
        var value = OptionalString(key);
        if (value is null)
        {
            return;
        }
        if (value.Length is < 1 || value.Length > maxLength ||
            value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '+' or ':' or '/')))
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' is not a safe identifier.");
        }
    }

    private void RequireEnum(string key, params string[] allowed)
    {
        if (!allowed.Contains(RequireString(key), StringComparer.Ordinal))
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' has an unsupported value.");
        }
    }

    private int RequireInt(string key, int minimum, int maximum)
    {
        if (Payload[key] is not JsonValue value || !value.TryGetValue<int>(out var parsed) ||
            parsed < minimum || parsed > maximum)
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' is outside its integer range.");
        }
        return parsed;
    }

    private int? OptionalInt(string key, int minimum, int maximum)
    {
        if (Payload[key] is null)
        {
            return null;
        }
        return RequireInt(key, minimum, maximum);
    }

    private long RequireLong(string key, long minimum, long maximum)
    {
        if (Payload[key] is not JsonValue value || !value.TryGetValue<long>(out var parsed) ||
            parsed < minimum || parsed > maximum)
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' is outside its integer range.");
        }
        return parsed;
    }

    private bool RequireBool(string key)
    {
        if (Payload[key] is not JsonValue value || !value.TryGetValue<bool>(out var parsed))
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' must be a boolean.");
        }
        return parsed;
    }

    private void RequireGuid(string key)
    {
        if (!Guid.TryParseExact(RequireString(key), "D", out var parsed) || parsed == Guid.Empty)
        {
            throw new InvalidDataException($"Handy acceptance field '{key}' must be a UUID.");
        }
    }

    internal static bool IsCaseId(string value) =>
        value.Length is >= 3 and <= 96 && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private static IReadOnlySet<string> Keys(params string[] values) =>
        new HashSet<string>(values, StringComparer.Ordinal);

    private static void RejectDuplicateFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        Inspect(document.RootElement, "event");
        return;

        static void Inspect(JsonElement element, string path)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                    {
                        throw new InvalidDataException($"Duplicate Handy acceptance field at {path}.");
                    }
                    Inspect(property.Value, $"{path}.{property.Name}");
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Inspect(item, $"{path}[{index++}]");
                }
            }
        }
    }
}

public sealed record AcceptanceHandyTelemetryRecord
{
    [JsonPropertyName("channel_authenticated")]
    public required bool ChannelAuthenticated { get; init; }

    [JsonPropertyName("event_ids")]
    public required IReadOnlyList<Guid> EventIds { get; init; }

    [JsonPropertyName("recording_session_id")]
    public Guid? RecordingSessionId { get; init; }

    [JsonPropertyName("trigger_origin")]
    public string? TriggerOrigin { get; init; }

    [JsonPropertyName("binding_canonical")]
    public string? BindingCanonical { get; init; }

    [JsonPropertyName("mode")]
    public string? Mode { get; init; }

    [JsonPropertyName("global_shortcut_callback_count")]
    public required int GlobalShortcutCallbackCount { get; init; }

    [JsonPropertyName("recording_started_count")]
    public required int RecordingStartedCount { get; init; }

    [JsonPropertyName("postprocess_request_count")]
    public required int PostprocessRequestCount { get; init; }

    [JsonPropertyName("first_trigger_monotonic_ms")]
    public long? FirstTriggerMonotonicMilliseconds { get; init; }

    [JsonPropertyName("last_trigger_monotonic_ms")]
    public long? LastTriggerMonotonicMilliseconds { get; init; }

    [JsonPropertyName("repeat_detected")]
    public required bool RepeatDetected { get; init; }

    [JsonPropertyName("selected_device_hmac")]
    public string? SelectedDeviceHmac { get; init; }

    [JsonPropertyName("sample_rate")]
    public int? SampleRate { get; init; }

    [JsonPropertyName("channels")]
    public int? Channels { get; init; }

    [JsonPropertyName("captured_samples")]
    public long? CapturedSamples { get; init; }

    [JsonPropertyName("audio_duration_ms")]
    public int? AudioDurationMilliseconds { get; init; }

    [JsonPropertyName("zero_sample")]
    public bool? ZeroSample { get; init; }

    [JsonPropertyName("capture_stop_reason")]
    public string? CaptureStopReason { get; init; }

    [JsonPropertyName("asr_hmac")]
    public string? AsrHmac { get; init; }

    [JsonPropertyName("asr_chars")]
    public int? AsrChars { get; init; }

    [JsonPropertyName("asr_model_id")]
    public string? AsrModelId { get; init; }

    [JsonPropertyName("asr_model_version")]
    public string? AsrModelVersion { get; init; }

    [JsonPropertyName("asr_success")]
    public bool? AsrSuccess { get; init; }

    [JsonPropertyName("content_lane")]
    public string? ContentLane { get; init; }

    [JsonPropertyName("marker_hmac")]
    public string? MarkerHmac { get; init; }

    [JsonPropertyName("marker_matched")]
    public bool? MarkerMatched { get; init; }

    [JsonPropertyName("postprocess_request_id")]
    public Guid? PostprocessRequestId { get; init; }

    [JsonPropertyName("postprocess_source_hmac")]
    public string? PostprocessSourceHmac { get; init; }

    [JsonPropertyName("postprocess_success")]
    public bool? PostprocessSuccess { get; init; }

    [JsonPropertyName("postprocess_error_code")]
    public string? PostprocessErrorCode { get; init; }

    [JsonPropertyName("postprocess_result_hmac")]
    public string? PostprocessResultHmac { get; init; }

    [JsonPropertyName("fallback_used")]
    public bool? FallbackUsed { get; init; }

    [JsonPropertyName("paste_attempt_count")]
    public required int PasteAttemptCount { get; init; }

    [JsonPropertyName("paste_completion_count")]
    public required int PasteCompletionCount { get; init; }

    [JsonPropertyName("paste_result_hmac")]
    public string? PasteResultHmac { get; init; }

    [JsonPropertyName("paste_method_id")]
    public string? PasteMethodId { get; init; }

    [JsonPropertyName("insertion_sequence")]
    public int? InsertionSequence { get; init; }

    [JsonPropertyName("notification_event_count")]
    public required int NotificationEventCount { get; init; }

    [JsonPropertyName("recovery_event_count")]
    public required int RecoveryEventCount { get; init; }

    [JsonPropertyName("notification_error_code")]
    public string? NotificationErrorCode { get; init; }

    [JsonPropertyName("recovery_source_hmac")]
    public string? RecoverySourceHmac { get; init; }

    [JsonPropertyName("fingerprint_algorithm")]
    public string FingerprintAlgorithm { get; init; } = AcceptanceFingerprint.Algorithm;

    public static AcceptanceHandyTelemetryRecord FromEvents(
        IReadOnlyList<HandyAcceptanceEvent> events,
        bool channelAuthenticated)
    {
        var callbacks = events.Where(item => item.Type == HandyAcceptanceEventTypes.GlobalShortcutCallback).ToArray();
        var recording = events.Where(item => item.Type == HandyAcceptanceEventTypes.RecordingStarted).ToArray();
        var audio = events.Where(item => item.Type == HandyAcceptanceEventTypes.AudioCaptureCompleted).ToArray();
        var asr = events.Where(item => item.Type == HandyAcceptanceEventTypes.AsrCompleted).ToArray();
        var postStart = events.Where(item => item.Type == HandyAcceptanceEventTypes.PostprocessRequestStarted).ToArray();
        var postTerminal = events.Where(item => item.Type == HandyAcceptanceEventTypes.PostprocessTerminal).ToArray();
        var pasteAttempts = events.Where(item => item.Type == HandyAcceptanceEventTypes.PasteAttempted).ToArray();
        var pasteCompletions = events.Where(item => item.Type == HandyAcceptanceEventTypes.PasteCompleted).ToArray();
        var notifications = events.Where(item => item.Type == HandyAcceptanceEventTypes.NotificationEmitted).ToArray();
        var recoveries = events.Where(item => item.Type == HandyAcceptanceEventTypes.RecoveryStateCreated).ToArray();
        var recordingIds = events.Where(item => item.RecordingSessionId.HasValue)
            .Select(item => item.RecordingSessionId!.Value).Distinct().ToArray();

        string? String(HandyAcceptanceEvent[] source, string key) =>
            source.Length == 1 ? source[0].Payload[key]?.GetValue<string>() : null;
        int? Int(HandyAcceptanceEvent[] source, string key) =>
            source.Length == 1 ? source[0].Payload[key]?.GetValue<int>() : null;
        long? Long(HandyAcceptanceEvent[] source, string key) =>
            source.Length == 1 ? source[0].Payload[key]?.GetValue<long>() : null;
        bool? Bool(HandyAcceptanceEvent[] source, string key) =>
            source.Length == 1 ? source[0].Payload[key]?.GetValue<bool>() : null;
        Guid? GuidValue(HandyAcceptanceEvent[] source, string key) =>
            source.Length == 1 && Guid.TryParseExact(source[0].Payload[key]?.GetValue<string>(), "D", out var parsed)
                ? parsed
                : null;
        var triggerEvents = callbacks.Concat(recording).OrderBy(item => item.MonotonicMilliseconds).ToArray();
        var callbackWindowCount = callbacks.Length == 1
            ? callbacks[0].Payload["callbacks_in_window"]?.GetValue<int>() ?? callbacks.Length
            : callbacks.Length;
        var recordingSequence = recording.Length == 1
            ? recording[0].Payload["recording_sequence"]?.GetValue<int>() ?? recording.Length
            : recording.Length;
        var repeatDetected = callbacks.Length > 1 || recording.Length > 1 || postStart.Length > 1 ||
                             callbackWindowCount > 1 || recordingSequence > 1;

        return new AcceptanceHandyTelemetryRecord
        {
            ChannelAuthenticated = channelAuthenticated,
            EventIds = events.Select(item => item.EventId).ToArray(),
            RecordingSessionId = recordingIds.Length == 1 ? recordingIds[0] : null,
            TriggerOrigin = String(recording, "trigger_origin"),
            BindingCanonical = String(recording, "binding_canonical"),
            Mode = String(recording, "mode"),
            GlobalShortcutCallbackCount = callbacks.Length,
            RecordingStartedCount = recording.Length,
            PostprocessRequestCount = postStart.Length,
            FirstTriggerMonotonicMilliseconds = triggerEvents.FirstOrDefault()?.MonotonicMilliseconds,
            LastTriggerMonotonicMilliseconds = triggerEvents.LastOrDefault()?.MonotonicMilliseconds,
            RepeatDetected = repeatDetected,
            SelectedDeviceHmac = String(recording, "selected_device_hmac"),
            SampleRate = Int(recording, "sample_rate"),
            Channels = Int(recording, "channels"),
            CapturedSamples = Long(audio, "captured_samples"),
            AudioDurationMilliseconds = Int(audio, "duration_ms"),
            ZeroSample = Bool(audio, "zero_sample"),
            CaptureStopReason = String(audio, "stop_reason"),
            AsrHmac = String(asr, "transcript_hmac"),
            AsrChars = Int(asr, "chars"),
            AsrModelId = String(asr, "model_id"),
            AsrModelVersion = String(asr, "model_version"),
            AsrSuccess = Bool(asr, "success"),
            ContentLane = String(asr, "content_lane"),
            MarkerHmac = String(asr, "marker_hmac"),
            MarkerMatched = Bool(asr, "marker_matched"),
            PostprocessRequestId = GuidValue(postStart, "request_id"),
            PostprocessSourceHmac = String(postStart, "source_hmac"),
            PostprocessSuccess = Bool(postTerminal, "success"),
            PostprocessErrorCode = String(postTerminal, "error_code"),
            PostprocessResultHmac = String(postTerminal, "result_hmac"),
            FallbackUsed = Bool(postTerminal, "fallback_used"),
            PasteAttemptCount = pasteAttempts.Length,
            PasteCompletionCount = pasteCompletions.Length,
            PasteResultHmac = String(pasteCompletions, "result_hmac"),
            PasteMethodId = String(pasteCompletions, "paste_method_id"),
            InsertionSequence = Int(pasteCompletions, "insertion_sequence"),
            NotificationEventCount = notifications.Length,
            RecoveryEventCount = recoveries.Length,
            NotificationErrorCode = String(notifications, "error_code"),
            RecoverySourceHmac = String(recoveries, "source_hmac")
        };
    }

    public void Validate()
    {
        if (FingerprintAlgorithm != AcceptanceFingerprint.Algorithm ||
            EventIds.Count != EventIds.Distinct().Count() || EventIds.Any(id => id == Guid.Empty) ||
            GlobalShortcutCallbackCount is < 0 or > 16 || RecordingStartedCount is < 0 or > 16 ||
            PostprocessRequestCount is < 0 or > 16 ||
            (FirstTriggerMonotonicMilliseconds.HasValue != LastTriggerMonotonicMilliseconds.HasValue) ||
            FirstTriggerMonotonicMilliseconds is < 0 ||
            LastTriggerMonotonicMilliseconds < FirstTriggerMonotonicMilliseconds ||
            (TriggerOrigin is not null && TriggerOrigin is not ("global_shortcut" or "cli" or "ipc" or "ui" or "unknown")) ||
            (ContentLane is not null && ContentLane is not ("physical_marker" or "deterministic_fixture" or "unbound")) ||
            (MarkerMatched == true) != (MarkerHmac is not null) ||
            PasteAttemptCount is < 0 or > 4 || PasteCompletionCount is < 0 or > 4 ||
            NotificationEventCount is < 0 or > 4 || RecoveryEventCount is < 0 or > 4)
        {
            throw new InvalidDataException("Handy acceptance telemetry summary is invalid.");
        }
        foreach (var value in new[]
                 {
                     SelectedDeviceHmac, AsrHmac, PostprocessSourceHmac, PostprocessResultHmac,
                     PasteResultHmac, RecoverySourceHmac, MarkerHmac
                 })
        {
            if (value is not null && !AcceptanceFingerprint.IsFingerprint(value))
            {
                throw new InvalidDataException("Handy acceptance telemetry contains an invalid session HMAC.");
            }
        }
    }
}
