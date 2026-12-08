using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed record AcceptanceProtocolEnvelope
{
    [JsonPropertyName("protocol_version")]
    public string ProtocolVersion { get; init; } = "2.0";

    [JsonPropertyName("message_id")]
    public Guid MessageId { get; init; } = Guid.NewGuid();

    [JsonPropertyName("session_id")]
    public required Guid SessionId { get; init; }

    [JsonPropertyName("case_id")]
    public string? CaseId { get; init; }

    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("sent_at")]
    public DateTimeOffset SentAt { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("payload")]
    public JsonObject Payload { get; init; } = new();
}

public static class AcceptanceProtocol
{
    public const int MaxMessageBytes = 32 * 1024;
    public const string PipePrefix = "HandyDualTranslatorBridge.Acceptance.v2";
    public const string ProbeTokenEnvironmentVariable = "HANDY_DUAL_TRANSLATOR_ACCEPTANCE_TOKEN";
    public const string FingerprintKeyEnvironmentVariable = "HANDY_DUAL_TRANSLATOR_ACCEPTANCE_HMAC_KEY";
    public const string HandyPipeEnvironmentVariable = "HANDY_DUAL_TRANSLATOR_ACCEPTANCE_PIPE";
    public const string HandySessionEnvironmentVariable = "HANDY_DUAL_TRANSLATOR_ACCEPTANCE_SESSION";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false
    };

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> PayloadKeys =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["session_hello"] = Keys("role", "auth_proof"),
            ["probe_ready"] = Keys("process_hash"),
            ["case_begin"] = Keys(
                "mode", "observation_window_ms", "prompt_id", "target_mode", "target_application",
                "content_lane", "expected_marker"),
            ["bridge_terminal"] = Keys("success", "result_hmac", "result_chars", "error_code"),
            ["handy_event"] = Keys("event"),
            ["case_finalize"] = Keys(),
            ["focus_snapshot"] = Keys("phase", "process_hash", "target_unchanged", "edge_visible_windows"),
            ["menu_popup"] = Keys("observed"),
            ["text_stable"] = Keys("delta_hmac", "delta_chars"),
            ["case_result"] = Keys(
                "logical_insertion_count",
                "inserted_delta_hmac",
                "inserted_delta_chars",
                "late_delta_observed",
                "late_observation_ms",
                "focus_before_hash",
                "focus_after_hash",
                "focus_unchanged",
                "foreground_trace",
                "system_menu_observed",
                "edge_visible_windows_before",
                "edge_visible_windows_after",
                "target_kind",
                "observer_kind",
                "target_process_identity_hmac",
                "target_control_identity_hmac",
                "target_objective_readback",
                "target_before_hmac",
                "target_after_hmac",
                "target_delta_hmac",
                "target_logical_insertion_count",
                "owner_confirmation_supplementary",
                "ui_notification_observed",
                "ui_recovery_control_observed",
                "ui_process_identity_hmac",
                "ui_control_identity_hmac",
                "ui_category",
                "ui_error_code",
                "ui_visible",
                "ui_enabled",
                "ui_observed_monotonic_ms",
                "ui_owner_action_monotonic_ms",
                "ui_process_id"),
            ["session_finalize"] = Keys()
        };

    public static string PipeName(Guid sessionId, string role = "probe")
    {
        if (sessionId == Guid.Empty || role is not ("probe" or "handy"))
        {
            throw new InvalidDataException("Acceptance pipe identity is invalid.");
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{sessionId:D}|{role}"));
        return $"{PipePrefix}.{role}.{Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant()}";
    }

    public static string ComputeAuthProof(string token, Guid sessionId, string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (sessionId == Guid.Empty || role is not ("wizard" or "probe" or "handy"))
        {
            throw new InvalidDataException("Acceptance authentication identity is invalid.");
        }
        var key = Encoding.UTF8.GetBytes(token);
        var message = Encoding.UTF8.GetBytes($"acceptance-pipe-auth-v2|{sessionId:D}|{role}");
        try
        {
            return Convert.ToHexString(HMACSHA256.HashData(key, message)).ToLowerInvariant();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(message);
        }
    }

    public static bool VerifyAuthProof(string token, Guid sessionId, string role, string? supplied)
    {
        if (!AcceptanceFingerprint.IsFingerprint(supplied))
        {
            return false;
        }
        var expected = ComputeAuthProof(token, sessionId, role);
        var left = Encoding.ASCII.GetBytes(expected);
        var right = Encoding.ASCII.GetBytes(supplied!);
        try
        {
            return CryptographicOperations.FixedTimeEquals(left, right);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(left);
            CryptographicOperations.ZeroMemory(right);
        }
    }

    public static byte[] Serialize(AcceptanceProtocolEnvelope envelope)
    {
        Validate(envelope);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
        if (bytes.Length > MaxMessageBytes)
        {
            throw new InvalidDataException("Acceptance protocol message exceeds the size limit.");
        }
        return bytes;
    }

    public static AcceptanceProtocolEnvelope Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxMessageBytes)
        {
            throw new InvalidDataException("Acceptance protocol message exceeds the size limit.");
        }
        RejectDuplicateFields(json);
        var envelope = JsonSerializer.Deserialize<AcceptanceProtocolEnvelope>(json, JsonOptions)
                       ?? throw new InvalidDataException("Acceptance protocol message is empty.");
        Validate(envelope);
        return envelope;
    }

    public static void Validate(AcceptanceProtocolEnvelope envelope)
    {
        if (envelope.ProtocolVersion != "2.0" || envelope.MessageId == Guid.Empty ||
            envelope.SessionId == Guid.Empty || !PayloadKeys.TryGetValue(envelope.Type, out var keys) ||
            envelope.Payload.Count != keys.Count || envelope.Payload.Any(pair => !keys.Contains(pair.Key)))
        {
            throw new InvalidDataException("Acceptance protocol envelope is invalid.");
        }
        if (envelope.CaseId is not null &&
            (envelope.CaseId.Length is < 3 or > 96 ||
             envelope.CaseId.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))))
        {
            throw new InvalidDataException("Acceptance protocol case id is invalid.");
        }
        var sessionMessage = envelope.Type is "session_hello" or "probe_ready" or "session_finalize";
        if (sessionMessage != (envelope.CaseId is null))
        {
            throw new InvalidDataException("Acceptance protocol case binding is invalid.");
        }
        switch (envelope.Type)
        {
            case "session_hello":
                RequireEnum(envelope.Payload, "role", "wizard", "probe", "handy");
                RequireFingerprint(envelope.Payload, "auth_proof", nullable: false);
                break;
            case "probe_ready":
                RequireSha256(envelope.Payload, "process_hash", nullable: false);
                break;
            case "case_begin":
                var mode = RequireEnum(envelope.Payload, "mode", "ordinary", "translated_success", "translated_failure");
                var observation = RequireInt(envelope.Payload, "observation_window_ms", 5_000, 45_000);
                if (mode == "translated_failure" && observation < 20_000)
                {
                    throw new InvalidDataException("Acceptance failure observation window is too short.");
                }
                RequireIdentifier(envelope.Payload, "prompt_id", 96);
                RequireEnum(envelope.Payload, "target_mode", "single_line", "multiline", "rich_text");
                var targetApplication = RequireEnum(envelope.Payload, "target_application", "insertion_probe", "notepad",
                    "edge_textarea", "codex_composer", "vscode_editor");
                if (targetApplication != "insertion_probe" && mode != "translated_success")
                {
                    throw new InvalidDataException("External acceptance targets are success-only.");
                }
                var lane = RequireEnum(
                    envelope.Payload, "content_lane", "physical_marker", "deterministic_fixture", "unbound");
                var marker = OptionalString(envelope.Payload, "expected_marker");
                if (lane == "physical_marker")
                {
                    ValidateSyntheticMarker(marker);
                }
                else if (marker is not null)
                {
                    throw new InvalidDataException("Only a physical-marker case may carry an expected marker.");
                }
                break;
            case "bridge_terminal":
                ValidateBridgeTerminal(envelope.Payload);
                break;
            case "handy_event":
                if (envelope.Payload["event"] is not JsonObject handyEvent)
                {
                    throw new InvalidDataException("Acceptance Handy event payload is invalid.");
                }
                _ = HandyAcceptanceEvent.Parse(handyEvent.ToJsonString());
                break;
            case "focus_snapshot":
                RequireEnum(envelope.Payload, "phase", "before", "after");
                RequireSha256(envelope.Payload, "process_hash", nullable: true);
                _ = RequireBool(envelope.Payload, "target_unchanged");
                _ = RequireInt(envelope.Payload, "edge_visible_windows", 0, 64);
                break;
            case "menu_popup":
                _ = RequireBool(envelope.Payload, "observed");
                break;
            case "text_stable":
                var stableHmac = RequireFingerprint(envelope.Payload, "delta_hmac", nullable: true);
                var stableChars = RequireInt(envelope.Payload, "delta_chars", 0, 1_000_000);
                if ((stableHmac is null) != (stableChars == 0))
                {
                    throw new InvalidDataException("Acceptance stable delta fields are inconsistent.");
                }
                break;
            case "case_result":
                ValidateCaseResult(envelope.Payload);
                break;
        }
        var serializedPayload = envelope.Payload.ToJsonString();
        if (serializedPayload.Contains("source_text", StringComparison.OrdinalIgnoreCase) ||
            serializedPayload.Contains("translated_text", StringComparison.OrdinalIgnoreCase) ||
            serializedPayload.Contains("window_title", StringComparison.OrdinalIgnoreCase) ||
            serializedPayload.Contains("token", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Acceptance protocol payload contains forbidden content fields.");
        }
    }

    private static IReadOnlySet<string> Keys(params string[] values) =>
        new HashSet<string>(values, StringComparer.Ordinal);

    private static void ValidateBridgeTerminal(JsonObject payload)
    {
        var success = RequireBool(payload, "success");
        var result = RequireFingerprint(payload, "result_hmac", nullable: true);
        var chars = RequireInt(payload, "result_chars", 0, 1_000_000);
        var error = RequireNullableIdentifier(payload, "error_code", 96);
        if (success ? result is null || chars == 0 || error is not null : result is not null || chars != 0 || error is null)
        {
            throw new InvalidDataException("Acceptance bridge terminal fields are inconsistent.");
        }
    }

    private static void ValidateCaseResult(JsonObject payload)
    {
        _ = RequireInt(payload, "logical_insertion_count", 0, 4);
        _ = RequireFingerprint(payload, "inserted_delta_hmac", nullable: true);
        _ = RequireInt(payload, "inserted_delta_chars", 0, 1_000_000);
        _ = RequireBool(payload, "late_delta_observed");
        _ = RequireInt(payload, "late_observation_ms", 5_000, 45_000);
        _ = RequireSha256(payload, "focus_before_hash", nullable: true);
        _ = RequireSha256(payload, "focus_after_hash", nullable: true);
        _ = RequireBool(payload, "focus_unchanged");
        _ = RequireBool(payload, "system_menu_observed");
        _ = RequireInt(payload, "edge_visible_windows_before", 0, 64);
        _ = RequireInt(payload, "edge_visible_windows_after", 0, 64);
        _ = RequireEnum(payload, "target_kind", "insertion_probe", "notepad", "edge_textarea",
            "codex_composer", "vscode_editor");
        _ = RequireEnum(payload, "observer_kind", "probe_delta", "uia_text", "local_dom_harness", "file_buffer");
        _ = RequireFingerprint(payload, "target_process_identity_hmac", nullable: true);
        _ = RequireFingerprint(payload, "target_control_identity_hmac", nullable: true);
        _ = RequireBool(payload, "target_objective_readback");
        _ = RequireFingerprint(payload, "target_before_hmac", nullable: true);
        _ = RequireFingerprint(payload, "target_after_hmac", nullable: true);
        _ = RequireFingerprint(payload, "target_delta_hmac", nullable: true);
        _ = RequireInt(payload, "target_logical_insertion_count", 0, 4);
        _ = RequireBool(payload, "owner_confirmation_supplementary");
        var notificationObserved = RequireBool(payload, "ui_notification_observed");
        var recoveryObserved = RequireBool(payload, "ui_recovery_control_observed");
        var uiProcess = RequireFingerprint(payload, "ui_process_identity_hmac", nullable: true);
        var uiControl = RequireFingerprint(payload, "ui_control_identity_hmac", nullable: true);
        _ = RequireNullableIdentifier(payload, "ui_category", 96);
        _ = RequireNullableIdentifier(payload, "ui_error_code", 96);
        var uiVisible = RequireBool(payload, "ui_visible");
        var uiEnabled = RequireBool(payload, "ui_enabled");
        var observedAt = RequireNullableLong(payload, "ui_observed_monotonic_ms", 0, long.MaxValue);
        var ownerActionAt = RequireNullableLong(payload, "ui_owner_action_monotonic_ms", 0, long.MaxValue);
        var uiProcessId = RequireNullableInt(payload, "ui_process_id", 1, int.MaxValue);
        var hasUiWitness = notificationObserved || recoveryObserved || uiVisible || uiEnabled ||
                           uiProcess is not null || uiControl is not null || observedAt is not null ||
                           ownerActionAt is not null || uiProcessId is not null;
        if (hasUiWitness && (!notificationObserved || !recoveryObserved || !uiVisible || !uiEnabled ||
                             uiProcess is null || uiControl is null || observedAt is null ||
                             ownerActionAt is null || uiProcessId is null))
        {
            throw new InvalidDataException("Acceptance UI witness fields are incomplete.");
        }
        if (payload["foreground_trace"] is not JsonArray trace || trace.Count is < 1 or > 256)
        {
            throw new InvalidDataException("Acceptance foreground trace is invalid.");
        }
        foreach (var node in trace)
        {
            if (node is not JsonObject item || item.Count != 4 ||
                !item.ContainsKey("monotonic_ms") || !item.ContainsKey("process_hash") ||
                !item.ContainsKey("target_foreground") || !item.ContainsKey("edge_process"))
            {
                throw new InvalidDataException("Acceptance foreground event shape is invalid.");
            }
            _ = RequireLong(item, "monotonic_ms", 0, long.MaxValue);
            _ = RequireSha256(item, "process_hash", nullable: true);
            _ = RequireBool(item, "target_foreground");
            _ = RequireBool(item, "edge_process");
        }
    }

    private static string RequireEnum(JsonObject payload, string key, params string[] allowed)
    {
        var value = RequireString(payload, key);
        if (!allowed.Contains(value, StringComparer.Ordinal))
        {
            throw new InvalidDataException($"Acceptance field '{key}' is invalid.");
        }
        return value;
    }

    private static string RequireIdentifier(JsonObject payload, string key, int maxLength)
    {
        var value = RequireString(payload, key);
        if (value.Length is < 1 || value.Length > maxLength ||
            value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '+' or ':')))
        {
            throw new InvalidDataException($"Acceptance field '{key}' is not a bounded identifier.");
        }
        return value;
    }

    private static string? RequireNullableIdentifier(JsonObject payload, string key, int maxLength) =>
        payload[key] is null ? null : RequireIdentifier(payload, key, maxLength);

    private static string RequireString(JsonObject payload, string key) =>
        payload[key] is JsonValue node && node.TryGetValue<string>(out var value)
            ? value
            : throw new InvalidDataException($"Acceptance field '{key}' must be a string.");

    private static string? OptionalString(JsonObject payload, string key) =>
        payload[key] is null ? null : RequireString(payload, key);

    private static void ValidateSyntheticMarker(string? marker)
    {
        if (marker is null || marker.Length is < 3 or > 48 ||
            marker.Any(character => !(char.IsLetterOrDigit(character) || character is ' ' or '-')) ||
            marker != marker.Trim() || marker.Contains("  ", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Acceptance expected marker is not a bounded synthetic phrase.");
        }
    }

    private static bool RequireBool(JsonObject payload, string key) =>
        payload[key] is JsonValue node && node.TryGetValue<bool>(out var value)
            ? value
            : throw new InvalidDataException($"Acceptance field '{key}' must be a boolean.");

    private static int RequireInt(JsonObject payload, string key, int minimum, int maximum)
    {
        if (payload[key] is not JsonValue node || !node.TryGetValue<int>(out var value) ||
            value < minimum || value > maximum)
        {
            throw new InvalidDataException($"Acceptance field '{key}' is outside its integer bounds.");
        }
        return value;
    }

    private static long RequireLong(JsonObject payload, string key, long minimum, long maximum)
    {
        if (payload[key] is not JsonValue node || !node.TryGetValue<long>(out var value) ||
            value < minimum || value > maximum)
        {
            throw new InvalidDataException($"Acceptance field '{key}' is outside its integer bounds.");
        }
        return value;
    }

    private static int? RequireNullableInt(JsonObject payload, string key, int minimum, int maximum) =>
        payload[key] is null ? null : RequireInt(payload, key, minimum, maximum);

    private static long? RequireNullableLong(JsonObject payload, string key, long minimum, long maximum) =>
        payload[key] is null ? null : RequireLong(payload, key, minimum, maximum);

    private static string? RequireFingerprint(JsonObject payload, string key, bool nullable)
    {
        if (payload[key] is null && nullable)
        {
            return null;
        }
        var value = RequireString(payload, key);
        if (!AcceptanceFingerprint.IsFingerprint(value))
        {
            throw new InvalidDataException($"Acceptance field '{key}' is not a session HMAC.");
        }
        return value;
    }

    private static string? RequireSha256(JsonObject payload, string key, bool nullable)
    {
        if (payload[key] is null && nullable)
        {
            return null;
        }
        var value = RequireString(payload, key);
        if (!AcceptanceCandidateIdentity.IsSha256(value))
        {
            throw new InvalidDataException($"Acceptance field '{key}' is not SHA-256.");
        }
        return value;
    }

    private static void RejectDuplicateFields(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            Inspect(document.RootElement, "acceptance message");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Acceptance protocol JSON is invalid.", ex);
        }

        static void Inspect(JsonElement element, string path)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                    {
                        throw new InvalidDataException($"Duplicate field in {path}.");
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

public sealed class AcceptancePipeServer : IAsyncDisposable
{
    private readonly Guid _sessionId;
    private readonly string _token;
    private readonly string _expectedClientRole;
    private readonly NamedPipeServerStream _pipe;
    private readonly Channel<AcceptanceProtocolEnvelope> _messages = Channel.CreateUnbounded<AcceptanceProtocolEnvelope>(
        new UnboundedChannelOptions { SingleReader = false, SingleWriter = true });
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task? _reader;

    private volatile bool _peerAuthenticated;

    public AcceptancePipeServer(Guid sessionId, string token, string expectedClientRole = "probe")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (expectedClientRole is not ("probe" or "handy"))
        {
            throw new InvalidDataException("Acceptance client role is invalid.");
        }
        _sessionId = sessionId;
        _token = token;
        _expectedClientRole = expectedClientRole;
        PipeName = AcceptanceProtocol.PipeName(sessionId, expectedClientRole);
        _pipe = new NamedPipeServerStream(
            PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }

    public string PipeName { get; }
    public ChannelReader<AcceptanceProtocolEnvelope> Messages => _messages.Reader;
    public bool IsConnected => _pipe.IsConnected;
    public bool IsAuthenticated => _peerAuthenticated;

    public async Task WaitForConnectionAsync(CancellationToken cancellationToken)
    {
        await _pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
        _reader = Task.Run(ReadLoopAsync);
        await SendAsync("session_hello", null, new JsonObject
            {
                ["role"] = "wizard",
                ["auth_proof"] = AcceptanceProtocol.ComputeAuthProof(_token, _sessionId, "wizard")
            }, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SendAsync(
        string type,
        string? caseId,
        JsonObject payload,
        CancellationToken cancellationToken)
    {
        var envelope = new AcceptanceProtocolEnvelope
        {
            SessionId = _sessionId,
            CaseId = caseId,
            Type = type,
            Payload = payload
        };
        var bytes = AcceptanceProtocol.Serialize(envelope);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _pipe.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _pipe.WriteAsync(new byte[] { (byte)'\n' }, cancellationToken).ConfigureAwait(false);
            await _pipe.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            using var reader = new StreamReader(
                _pipe,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
                detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096,
                leaveOpen: true);
            while (!_stop.IsCancellationRequested && _pipe.IsConnected)
            {
                var line = await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }
                var message = AcceptanceProtocol.Parse(line);
                if (message.SessionId != _sessionId)
                {
                    throw new InvalidDataException("Acceptance pipe session mismatch.");
                }
                if (!_peerAuthenticated)
                {
                    ValidatePeerHello(message, _expectedClientRole);
                    _peerAuthenticated = true;
                }
                else if (message.Type == "session_hello")
                {
                    throw new InvalidDataException("Duplicate acceptance authentication hello.");
                }
                await _messages.Writer.WriteAsync(message, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _messages.Writer.TryComplete();
        }
    }

    private void ValidatePeerHello(AcceptanceProtocolEnvelope message, string role)
    {
        if (message.Type != "session_hello" || message.CaseId is not null ||
            message.Payload["role"]?.GetValue<string>() != role ||
            !AcceptanceProtocol.VerifyAuthProof(
                _token,
                _sessionId,
                role,
                message.Payload["auth_proof"]?.GetValue<string>()))
        {
            throw new InvalidDataException("Acceptance client authentication failed.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_pipe.IsConnected)
        {
            try
            {
                await SendAsync("session_finalize", null, new JsonObject(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
            }
        }
        _pipe.Dispose();
        if (_reader is not null)
        {
            try
            {
                await _reader.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
            }
        }
        _writeLock.Dispose();
        _stop.Dispose();
    }
}

public sealed class AcceptancePipeClient : IAsyncDisposable
{
    private readonly Guid _sessionId;
    private readonly string _token;
    private readonly string _role;
    private readonly NamedPipeClientStream _pipe;
    private readonly Channel<AcceptanceProtocolEnvelope> _messages = Channel.CreateUnbounded<AcceptanceProtocolEnvelope>(
        new UnboundedChannelOptions { SingleReader = false, SingleWriter = true });
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task? _reader;

    private volatile bool _peerAuthenticated;

    public AcceptancePipeClient(Guid sessionId, string pipeName, string token, string role = "probe")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (role is not ("probe" or "handy"))
        {
            throw new InvalidDataException("Acceptance client role is invalid.");
        }
        _sessionId = sessionId;
        _token = token;
        _role = role;
        if (pipeName != AcceptanceProtocol.PipeName(sessionId, role))
        {
            throw new InvalidDataException("Acceptance pipe name does not match the session.");
        }
        _pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
    }

    public ChannelReader<AcceptanceProtocolEnvelope> Messages => _messages.Reader;
    public bool IsAuthenticated => _peerAuthenticated;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        await _pipe.ConnectAsync(cancellationToken).ConfigureAwait(false);
        _reader = Task.Run(ReadLoopAsync);
        await SendAsync("session_hello", null, new JsonObject
            {
                ["role"] = _role,
                ["auth_proof"] = AcceptanceProtocol.ComputeAuthProof(_token, _sessionId, _role)
            }, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SendAsync(string type, string? caseId, JsonObject payload, CancellationToken cancellationToken)
    {
        var bytes = AcceptanceProtocol.Serialize(new AcceptanceProtocolEnvelope
        {
            SessionId = _sessionId,
            CaseId = caseId,
            Type = type,
            Payload = payload
        });
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _pipe.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _pipe.WriteAsync(new byte[] { (byte)'\n' }, cancellationToken).ConfigureAwait(false);
            await _pipe.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            using var reader = new StreamReader(
                _pipe,
                new UTF8Encoding(false, true),
                detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096,
                leaveOpen: true);
            while (!_stop.IsCancellationRequested && _pipe.IsConnected)
            {
                var line = await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }
                var message = AcceptanceProtocol.Parse(line);
                if (message.SessionId != _sessionId)
                {
                    throw new InvalidDataException("Acceptance pipe session mismatch.");
                }
                if (!_peerAuthenticated)
                {
                    if (message.Type != "session_hello" || message.CaseId is not null ||
                        message.Payload["role"]?.GetValue<string>() != "wizard" ||
                        !AcceptanceProtocol.VerifyAuthProof(
                            _token,
                            _sessionId,
                            "wizard",
                            message.Payload["auth_proof"]?.GetValue<string>()))
                    {
                        throw new InvalidDataException("Acceptance server authentication failed.");
                    }
                    _peerAuthenticated = true;
                }
                else if (message.Type == "session_hello")
                {
                    throw new InvalidDataException("Duplicate acceptance authentication hello.");
                }
                await _messages.Writer.WriteAsync(message, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _messages.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _pipe.Dispose();
        if (_reader is not null)
        {
            try
            {
                await _reader.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
            }
        }
        _writeLock.Dispose();
        _stop.Dispose();
    }
}
