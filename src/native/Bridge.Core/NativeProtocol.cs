using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class ProtocolEnvelope
{
    private static readonly HashSet<string> MessageTypes = new(StringComparer.Ordinal)
    {
        "hello",
        "capabilities",
        "initialize",
        "translate",
        "cancel",
        "result",
        "error",
        "diagnostic",
        "heartbeat"
    };

    public string ProtocolVersion { get; set; } = BridgeConstants.ProtocolVersion;
    public string MessageId { get; set; } = Guid.NewGuid().ToString("D");
    public string Type { get; set; } = "";
    public string SentAt { get; set; } = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    public JsonObject Payload { get; set; } = [];

    public static ProtocolEnvelope Create(string type, JsonObject payload, string? messageId = null) =>
        new()
        {
            Type = type,
            Payload = payload,
            MessageId = messageId ?? Guid.NewGuid().ToString("D"),
            SentAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
        };

    public void Validate()
    {
        if (!string.Equals(ProtocolVersion, BridgeConstants.ProtocolVersion, StringComparison.Ordinal))
        {
            throw new BridgeException("IPC_PROTOCOL_MISMATCH", $"Unsupported protocol version {ProtocolVersion}.");
        }

        ProtocolPayloadValidator.RequireUuid(MessageId, "message_id");
        if (!MessageTypes.Contains(Type))
        {
            throw new BridgeException("IPC_PROTOCOL_MISMATCH", $"Unsupported message type '{Type}'.");
        }

        ProtocolPayloadValidator.RequireDateTime(SentAt, "sent_at");
        ProtocolPayloadValidator.Validate(Type, Payload);
    }
}

public static class NativeProtocolJson
{
    private static readonly string[] EnvelopeKeys = ["message_id", "payload", "protocol_version", "sent_at", "type"];

    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    public static byte[] Serialize(ProtocolEnvelope envelope)
    {
        envelope.Validate();
        var node = new JsonObject
        {
            ["protocol_version"] = envelope.ProtocolVersion,
            ["message_id"] = envelope.MessageId,
            ["type"] = envelope.Type,
            ["sent_at"] = envelope.SentAt,
            ["payload"] = envelope.Payload.DeepClone()
        };
        return JsonSerializer.SerializeToUtf8Bytes(node, Options);
    }

    public static ProtocolEnvelope Deserialize(ReadOnlySpan<byte> bytes)
    {
        try
        {
            RejectDuplicateProperties(bytes);
            var node = JsonNode.Parse(bytes) as JsonObject
                       ?? throw new BridgeException("INVALID_REQUEST", "Envelope must be a JSON object.");
            ProtocolPayloadValidator.RequireExactKeys(node, EnvelopeKeys, "Envelope");
            var payload = node["payload"] as JsonObject
                          ?? throw new BridgeException("INVALID_REQUEST", "Envelope payload must be an object.");
            var envelope = new ProtocolEnvelope
            {
                ProtocolVersion = ProtocolPayloadValidator.GetRequiredString(node, "protocol_version"),
                MessageId = ProtocolPayloadValidator.GetRequiredString(node, "message_id"),
                Type = ProtocolPayloadValidator.GetRequiredString(node, "type"),
                SentAt = ProtocolPayloadValidator.GetRequiredString(node, "sent_at"),
                Payload = payload
            };
            envelope.Validate();
            return envelope;
        }
        catch (BridgeException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new BridgeException("INVALID_REQUEST", "Malformed protocol JSON.", ex);
        }
    }

    private static void RejectDuplicateProperties(ReadOnlySpan<byte> bytes)
    {
        using var document = JsonDocument.Parse(bytes.ToArray());
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new BridgeException("INVALID_REQUEST", "Envelope must be a JSON object.");
        }

        RejectDuplicateProperties(document.RootElement, "Envelope");
        if (document.RootElement.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object)
        {
            RejectDuplicateProperties(payload, "payload");
        }
    }

    private static void RejectDuplicateProperties(JsonElement element, string label)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw new BridgeException("IPC_PROTOCOL_MISMATCH", $"Duplicate {label} field '{property.Name}'.");
            }
        }
    }
}

internal static partial class ProtocolPayloadValidator
{
    private static readonly string[] ExtensionHelloKeys = ["extension_version", "instance_id", "protocol_version", "supported_features"];
    private static readonly string[] HostHelloKeys = ["application_version", "build_id", "challenge", "features", "origin", "process_id", "protocol_version"];
    private static readonly HashSet<string> LocalModels = new(StringComparer.Ordinal)
    {
        BridgeConstants.SelectedModelId,
        BridgeConstants.ChromiumLocalModelId
    };
    private static readonly HashSet<string> LanguagePairStates = new(StringComparer.Ordinal)
    {
        "available", "downloadable", "downloading", "unavailable"
    };
    private static readonly HashSet<string> ErrorClassifications = new(StringComparer.Ordinal)
    {
        "retryable", "blocked", "terminal"
    };

    public static void Validate(string type, JsonObject payload)
    {
        switch (type)
        {
            case "hello":
                ValidateHello(payload);
                break;
            case "capabilities":
                RequireExactKeys(payload,
                    ["api_present", "browser_version", "document_context", "error_code", "language_pair_state", "provider_id", "warm_latency_ms"],
                    "capabilities payload");
                RequireProvider(payload);
                RequireString(payload, "browser_version", 1, 512);
                RequireEnum(payload, "document_context", ["service_worker"]);
                RequireEnum(payload, "language_pair_state", LanguagePairStates);
                RequireNullableErrorCode(payload, "error_code");
                RequireBool(payload, "api_present");
                RequireNullableInt(payload, "warm_latency_ms", 0, 600_000);
                break;
            case "initialize":
                RequireExactKeys(payload, ["provider_id", "request_id", "source_language", "target_language"], "initialize payload");
                RequireUuid(GetRequiredString(payload, "request_id"), "request_id");
                RequireProvider(payload);
                RequireLanguagePair(payload);
                break;
            case "translate":
                RequireExactKeys(payload,
                    ["deadline_utc", "generation_id", "model_id", "normalization_version", "provider_id", "request_id", "source_language", "source_text", "target_language"],
                    "translate payload");
                RequireUuid(GetRequiredString(payload, "request_id"), "request_id");
                RequireUuid(GetRequiredString(payload, "generation_id"), "generation_id");
                RequireModel(payload);
                RequireProvider(payload);
                RequireLanguagePair(payload);
                var sourceText = RequireString(payload, "source_text", 1, 12_000);
                if (string.IsNullOrWhiteSpace(sourceText))
                {
                    throw new BridgeException("EMPTY_SOURCE_TEXT", "source_text must contain non-whitespace text.");
                }
                RequireDateTime(GetRequiredString(payload, "deadline_utc"), "deadline_utc");
                RequireEnum(payload, "normalization_version", ["1"]);
                break;
            case "cancel":
                RequireExactKeys(payload, ["reason", "request_id"], "cancel payload");
                RequireUuid(GetRequiredString(payload, "request_id"), "request_id");
                RequireString(payload, "reason", 1, 64);
                break;
            case "result":
                RequireExactKeys(payload,
                    ["duration_ms", "generation_id", "model_id", "normalization_version", "provider_id", "request_id", "result_chars", "source_chars", "translated_text", "transport_route"],
                    "result payload");
                RequireUuid(GetRequiredString(payload, "request_id"), "request_id");
                RequireUuid(GetRequiredString(payload, "generation_id"), "generation_id");
                RequireModel(payload);
                RequireProvider(payload);
                var translatedText = RequireString(payload, "translated_text", 1, 50_000);
                RequireInt(payload, "source_chars", 1, 12_000);
                var resultChars = RequireInt(payload, "result_chars", 1, 50_000);
                if (resultChars != translatedText.Length)
                {
                    throw new BridgeException("PROVIDER_PROVENANCE_MISMATCH", "result_chars does not match translated_text length.");
                }
                RequireInt(payload, "duration_ms", 0, 600_000);
                RequireEnum(payload, "normalization_version", ["1"]);
                RequireEnum(payload, "transport_route", ["chromium_translator_api"]);
                break;
            case "error":
                RequireExactKeys(payload,
                    ["classification", "error_code", "provider_id", "request_id", "retryable", "user_message_ru"],
                    "error payload");
                RequireNullableUuid(payload, "request_id");
                RequireProvider(payload);
                RequireErrorCode(payload, "error_code");
                var retryable = RequireBool(payload, "retryable");
                var classification = RequireEnum(payload, "classification", ErrorClassifications);
                if (retryable != string.Equals(classification, "retryable", StringComparison.Ordinal))
                {
                    throw new BridgeException("IPC_PROTOCOL_MISMATCH", "Error retryable and classification fields disagree.");
                }
                RequireString(payload, "user_message_ru", 1, 256);
                break;
            case "diagnostic":
                RequireExactKeys(payload,
                    ["duration_ms", "error_code", "manual_gate", "phase", "provider_id", "request_id", "result_chars", "retryable", "source_chars", "terminal_status"],
                    "diagnostic payload");
                RequireNullableUuid(payload, "request_id");
                RequireProvider(payload);
                RequireString(payload, "phase", 1, 64);
                RequireNullableErrorCode(payload, "error_code");
                RequireNullableBool(payload, "retryable");
                RequireNullableInt(payload, "duration_ms", 0, 600_000);
                RequireNullableInt(payload, "source_chars", 0, 12_000);
                RequireNullableInt(payload, "result_chars", 0, 50_000);
                RequireNullableString(payload, "manual_gate", 64);
                RequireNullableString(payload, "terminal_status", 32);
                break;
            case "heartbeat":
                RequireExactKeys(payload, ["extension_version", "instance_id"], "heartbeat payload");
                RequireString(payload, "extension_version", 1, 32);
                RequireString(payload, "instance_id", 32, 32);
                break;
            default:
                throw new BridgeException("IPC_PROTOCOL_MISMATCH", $"Unsupported message type '{type}'.");
        }
    }

    private static void ValidateHello(JsonObject payload)
    {
        var keys = payload.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
        if (keys.SequenceEqual(ExtensionHelloKeys, StringComparer.Ordinal))
        {
            RequireString(payload, "extension_version", 1, 32);
            RequireEnum(payload, "protocol_version", [BridgeConstants.ProtocolVersion]);
            var instanceId = RequireString(payload, "instance_id", 32, 32);
            if (!ChromeExtensionIdRegex().IsMatch(instanceId))
            {
                throw new BridgeException("INVALID_REQUEST", "instance_id is invalid.");
            }
            RequireStringArray(payload, "supported_features", 1, 32, 64);
            return;
        }

        if (keys.SequenceEqual(HostHelloKeys, StringComparer.Ordinal))
        {
            RequireString(payload, "application_version", 1, 32);
            RequireEnum(payload, "protocol_version", [BridgeConstants.ProtocolVersion]);
            RequireString(payload, "origin", 1, 256);
            RequireInt(payload, "process_id", 1, int.MaxValue);
            RequireString(payload, "challenge", 32, 256);
            RequireString(payload, "build_id", 1, 64);
            RequireStringArray(payload, "features", 1, 32, 64);
            return;
        }

        throw new BridgeException("IPC_PROTOCOL_MISMATCH", "hello payload fields do not match a protocol v2 variant.");
    }

    public static void RequireExactKeys(JsonObject payload, IEnumerable<string> expectedKeys, string label)
    {
        var actual = payload.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
        var expected = expectedKeys.Order(StringComparer.Ordinal).ToArray();
        if (!actual.SequenceEqual(expected, StringComparer.Ordinal))
        {
            throw new BridgeException("IPC_PROTOCOL_MISMATCH", $"{label} fields do not match protocol v2.");
        }
    }

    public static string GetRequiredString(JsonObject payload, string key)
    {
        if (payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed))
        {
            return parsed;
        }
        throw new BridgeException("INVALID_REQUEST", $"{key} must be a string.");
    }

    public static void RequireUuid(string value, string field)
    {
        if (!Guid.TryParseExact(value, "D", out _) || !UuidRegex().IsMatch(value))
        {
            throw new BridgeException("INVALID_REQUEST", $"{field} is invalid.");
        }
    }

    public static void RequireDateTime(string value, string field)
    {
        if (!DateTimeRegex().IsMatch(value) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            throw new BridgeException("INVALID_REQUEST", $"{field} is invalid.");
        }
    }

    private static string RequireString(JsonObject payload, string key, int minLength, int maxLength)
    {
        var value = GetRequiredString(payload, key);
        if (value.Length < minLength || value.Length > maxLength)
        {
            throw new BridgeException("INVALID_REQUEST", $"{key} is invalid.");
        }
        return value;
    }

    private static void RequireNullableString(JsonObject payload, string key, int maxLength)
    {
        if (payload[key] is null)
        {
            return;
        }
        RequireString(payload, key, 1, maxLength);
    }

    private static bool RequireBool(JsonObject payload, string key)
    {
        if (payload[key] is JsonValue value && value.TryGetValue<bool>(out var parsed))
        {
            return parsed;
        }
        throw new BridgeException("INVALID_REQUEST", $"{key} must be a boolean.");
    }

    private static void RequireNullableBool(JsonObject payload, string key)
    {
        if (payload[key] is not null)
        {
            RequireBool(payload, key);
        }
    }

    private static int RequireInt(JsonObject payload, string key, int minValue, int maxValue)
    {
        if (payload[key] is JsonValue value && value.TryGetValue<int>(out var parsed) && parsed >= minValue && parsed <= maxValue)
        {
            return parsed;
        }
        throw new BridgeException("INVALID_REQUEST", $"{key} is invalid.");
    }

    private static void RequireNullableInt(JsonObject payload, string key, int minValue, int maxValue)
    {
        if (payload[key] is not null)
        {
            RequireInt(payload, key, minValue, maxValue);
        }
    }

    private static string RequireEnum(JsonObject payload, string key, IEnumerable<string> allowed)
    {
        var value = GetRequiredString(payload, key);
        if (!allowed.Contains(value, StringComparer.Ordinal))
        {
            throw new BridgeException("INVALID_REQUEST", $"{key} is invalid.");
        }
        return value;
    }

    private static void RequireProvider(JsonObject payload) =>
        RequireEnum(payload, "provider_id", [BridgeConstants.ChromiumLocalProviderId]);

    private static void RequireModel(JsonObject payload) =>
        RequireEnum(payload, "model_id", LocalModels);

    private static void RequireLanguagePair(JsonObject payload)
    {
        RequireEnum(payload, "source_language", [BridgeConstants.SourceLanguage]);
        RequireEnum(payload, "target_language", [BridgeConstants.TargetLanguage]);
    }

    private static void RequireNullableUuid(JsonObject payload, string key)
    {
        if (payload[key] is not null)
        {
            RequireUuid(GetRequiredString(payload, key), key);
        }
    }

    private static void RequireErrorCode(JsonObject payload, string key)
    {
        var value = GetRequiredString(payload, key);
        if (!ErrorCodeRegex().IsMatch(value))
        {
            throw new BridgeException("INVALID_REQUEST", $"{key} is invalid.");
        }
    }

    private static void RequireNullableErrorCode(JsonObject payload, string key)
    {
        if (payload[key] is not null)
        {
            RequireErrorCode(payload, key);
        }
    }

    private static void RequireStringArray(JsonObject payload, string key, int minItems, int maxItems, int maxLength)
    {
        if (payload[key] is not JsonArray values || values.Count < minItems || values.Count > maxItems)
        {
            throw new BridgeException("INVALID_REQUEST", $"{key} is invalid.");
        }

        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in values)
        {
            if (item is not JsonValue value || !value.TryGetValue<string>(out var parsed) ||
                parsed.Length is < 1 || parsed.Length > maxLength || !unique.Add(parsed))
            {
                throw new BridgeException("INVALID_REQUEST", $"{key} is invalid.");
            }
        }
    }

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UuidRegex();

    [GeneratedRegex("^\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}(?:\\.\\d{1,7})?(?:Z|[+-]\\d{2}:\\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex DateTimeRegex();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCodeRegex();

    [GeneratedRegex("^[a-p]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex ChromeExtensionIdRegex();
}

public static class NativeFraming
{
    public const int MaxInboundBytes = 1024 * 1024;

    public static async Task<ProtocolEnvelope?> ReadEnvelopeAsync(Stream stream, CancellationToken cancellationToken)
    {
        var prefix = await ReadExactlyOrNullAsync(stream, 4, cancellationToken).ConfigureAwait(false);
        if (prefix is null)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length <= 0)
        {
            throw new BridgeException("IPC_MESSAGE_TOO_LARGE", "Native message length must be positive.");
        }

        if (length > MaxInboundBytes)
        {
            throw new BridgeException("IPC_MESSAGE_TOO_LARGE", "Native message exceeds 1 MiB.");
        }

        var body = await ReadExactlyOrNullAsync(stream, length, cancellationToken).ConfigureAwait(false)
                   ?? throw new BridgeException("INVALID_REQUEST", "Native message ended before declared length.");
        return NativeProtocolJson.Deserialize(body);
    }

    public static async Task WriteEnvelopeAsync(Stream stream, ProtocolEnvelope envelope, CancellationToken cancellationToken)
    {
        var body = NativeProtocolJson.Serialize(envelope);
        if (body.Length > MaxInboundBytes)
        {
            throw new BridgeException("IPC_MESSAGE_TOO_LARGE", "Native message exceeds 1 MiB.");
        }

        var prefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, body.Length);
        await stream.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string ToDebugJson(ProtocolEnvelope envelope) =>
        Encoding.UTF8.GetString(NativeProtocolJson.Serialize(envelope));

    private static async Task<byte[]?> ReadExactlyOrNullAsync(Stream stream, int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return offset == 0 ? null : throw new EndOfStreamException();
            }

            offset += read;
        }

        return buffer;
    }
}
