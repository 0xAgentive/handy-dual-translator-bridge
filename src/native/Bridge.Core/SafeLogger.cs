using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed partial class SafeLogger
{
    private const long MaxLogBytes = 4L * 1024 * 1024;
    private static readonly HashSet<string> NullableKeys = new(StringComparer.Ordinal)
    {
        "error_code", "manual_gate", "phase", "request_id", "retryable", "terminal_status"
    };
    private static readonly HashSet<string> IntegerKeys = new(StringComparer.Ordinal)
    {
        "browser_start_ms", "clear_previous_ms", "duration_ms", "metadata_rejected_count", "page_ready_ms", "port",
        "queue_depth", "result_chars", "result_wait_ms", "source_chars", "submit_source_ms", "total_ms",
        "verify_languages_ms", "warm_latency_ms", "witness_ms"
    };
    private static readonly HashSet<string> BooleanKeys = new(StringComparer.Ordinal)
    {
        "api_present", "config_migrated", "context_deleted", "discovery_deleted", "focus_unchanged", "headless", "retryable", "secret_migrated"
    };
    private static readonly HashSet<string> HashKeys = new(StringComparer.Ordinal)
    {
        "result_hash", "source_hash", "source_readback_hash", "witness_result_hash"
    };
    private static readonly HashSet<string> IdentifierKeys = new(StringComparer.Ordinal)
    {
        "document_context", "language_pair_state", "locator_strategy_id", "manual_gate", "phase", "terminal_status", "witness_strategy_id"
    };
    private static readonly HashSet<string> VersionKeys = new(StringComparer.Ordinal)
    {
        "browser_version", "extension_version", "product_version", "protocol_version", "runtime_version"
    };
    private static readonly HashSet<string> KnownMetadataKeys = new(
        NullableKeys
            .Concat(IntegerKeys)
            .Concat(BooleanKeys)
            .Concat(HashKeys)
            .Concat(IdentifierKeys)
            .Concat(VersionKeys)
            .Concat([
                "exception", "extension_id", "host", "input_strategy", "model_id", "provider_id", "requested_model_id",
                "source_language", "target_language", "transport_route"
            ]),
        StringComparer.Ordinal);

    private readonly string _logPath;
    private readonly string _archiveLogPath;
    private readonly object _lock = new();

    public SafeLogger(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);
        _logPath = Path.Combine(logDirectory, "bridge.jsonl");
        _archiveLogPath = _logPath + ".1";
    }

    public string LogPath => _logPath;

    public void Info(string component, string state, IDictionary<string, object?>? metadata = null) =>
        Write("info", component, state, metadata);

    public void Warn(string component, string state, IDictionary<string, object?>? metadata = null) =>
        Write("warn", component, state, metadata);

    public void Error(string component, string state, string errorCode, IDictionary<string, object?>? metadata = null)
    {
        var merged = metadata is null
            ? new Dictionary<string, object?>()
            : new Dictionary<string, object?>(metadata);
        merged["error_code"] = errorCode;
        Write("error", component, state, merged);
    }

    public static bool TrySanitizeExistingLine(string line, out string sanitized)
    {
        sanitized = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var root = document.RootElement;
            if (!root.TryGetProperty("timestamp", out var timestampElement) ||
                timestampElement.ValueKind != JsonValueKind.String ||
                !DateTimeOffset.TryParse(timestampElement.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp) ||
                !TryReadSafeString(root, "level", out var level) || level is not ("info" or "warn" or "error") ||
                !TryReadSafeIdentifier(root, "component", out var component) ||
                !TryReadSafeIdentifier(root, "state", out var state))
            {
                return false;
            }

            var entry = CreateBaseEntry(timestamp, level, component, state);
            var rejected = 0;
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name is "timestamp" or "level" or "component" or "state")
                {
                    continue;
                }
                if (!TryNormalizeJsonValue(property.Name, property.Value, out var normalized))
                {
                    rejected++;
                    continue;
                }
                entry[property.Name] = normalized;
            }
            if (rejected > 0)
            {
                entry["metadata_rejected_count"] = rejected;
            }
            sanitized = JsonSerializer.Serialize(entry);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void Write(string level, string component, string state, IDictionary<string, object?>? metadata)
    {
        var safeComponent = IsIdentifier(component, 64) ? component : "invalid_component";
        var safeState = IsIdentifier(state, 64) ? state : "invalid_state";
        var entry = CreateBaseEntry(DateTimeOffset.UtcNow, level, safeComponent, safeState);
        var rejected = 0;
        if (metadata is not null)
        {
            foreach (var (key, value) in metadata)
            {
                if (!TryNormalizeValue(key, value, out var normalized))
                {
                    rejected++;
                    continue;
                }
                entry[key] = normalized;
            }
        }
        if (rejected > 0)
        {
            entry["metadata_rejected_count"] = rejected;
        }

        var line = JsonSerializer.Serialize(entry);
        var lineWithTerminator = line + Environment.NewLine;
        var encodedLength = Encoding.UTF8.GetByteCount(lineWithTerminator);
        lock (_lock)
        {
            RotateIfNeeded(encodedLength);
            File.AppendAllText(_logPath, lineWithTerminator);
        }
    }

    private void RotateIfNeeded(long upcomingBytes)
    {
        if (!File.Exists(_logPath))
        {
            return;
        }

        var currentLength = new FileInfo(_logPath).Length;
        if (currentLength + upcomingBytes <= MaxLogBytes)
        {
            return;
        }

        if (currentLength <= MaxLogBytes)
        {
            File.Move(_logPath, _archiveLogPath, overwrite: true);
            return;
        }

        var temporaryArchive = _archiveLogPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var source = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var destination = new FileStream(temporaryArchive, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var start = Math.Max(0, source.Length - MaxLogBytes);
                source.Position = start;
                if (start > 0)
                {
                    while (source.ReadByte() is var value && value >= 0 && value != '\n')
                    {
                    }
                }
                source.CopyTo(destination);
                destination.Flush(flushToDisk: true);
            }
            File.Move(temporaryArchive, _archiveLogPath, overwrite: true);
            File.Delete(_logPath);
        }
        finally
        {
            if (File.Exists(temporaryArchive))
            {
                File.Delete(temporaryArchive);
            }
        }
    }

    private static Dictionary<string, object?> CreateBaseEntry(DateTimeOffset timestamp, string level, string component, string state) => new()
    {
        ["timestamp"] = timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        ["level"] = level,
        ["component"] = component,
        ["state"] = state
    };

    private static bool TryNormalizeJsonValue(string key, JsonElement value, out object? normalized)
    {
        normalized = null;
        if (!KnownMetadataKeys.Contains(key))
        {
            return false;
        }
        if (value.ValueKind == JsonValueKind.Null)
        {
            return NullableKeys.Contains(key);
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => TryNormalizeValue(key, value.GetString(), out normalized),
            JsonValueKind.True => TryNormalizeValue(key, true, out normalized),
            JsonValueKind.False => TryNormalizeValue(key, false, out normalized),
            JsonValueKind.Number when value.TryGetInt64(out var integer) => TryNormalizeValue(key, integer, out normalized),
            _ => false
        };
    }

    private static bool TryNormalizeValue(string key, object? value, out object? normalized)
    {
        normalized = null;
        if (!KnownMetadataKeys.Contains(key))
        {
            return false;
        }
        if (value is null)
        {
            return NullableKeys.Contains(key);
        }

        if (IntegerKeys.Contains(key))
        {
            if (!TryInteger(value, out var integer) || integer < 0 || integer > IntegerMaximum(key))
            {
                return false;
            }
            normalized = integer;
            return true;
        }
        if (BooleanKeys.Contains(key))
        {
            if (value is not bool boolean)
            {
                return false;
            }
            normalized = boolean;
            return true;
        }
        if (value is not string text || ContainsSensitiveShape(text))
        {
            return false;
        }

        var valid = key switch
        {
            "request_id" => Guid.TryParseExact(text, "D", out _),
            "provider_id" => TranslationProviders.IsProviderId(text),
            "model_id" or "requested_model_id" => TranslationProviders.IsAcceptedModelId(text),
            "source_language" => text == BridgeConstants.SourceLanguage,
            "target_language" => text == BridgeConstants.TargetLanguage,
            "transport_route" => text is "isolated_edge_playwright" or "chromium_translator_api",
            "input_strategy" => text is "browser_input" or "url_query" or "translator_api",
            "host" => text == "127.0.0.1",
            "extension_id" => text == BridgeConstants.ExtensionId,
            "error_code" => ErrorCodeRegex().IsMatch(text),
            "exception" => ExceptionRegex().IsMatch(text),
            _ when HashKeys.Contains(key) => HashRegex().IsMatch(text),
            _ when IdentifierKeys.Contains(key) => IsIdentifier(text, 64),
            _ when VersionKeys.Contains(key) => IsSafeVersion(key, text),
            _ => false
        };
        if (!valid)
        {
            return false;
        }
        normalized = text;
        return true;
    }

    private static bool TryInteger(object value, out long integer)
    {
        integer = 0;
        return value switch
        {
            byte item => (integer = item) >= 0,
            short item => (integer = item) >= 0,
            int item => (integer = item) >= 0,
            long item => (integer = item) >= 0,
            uint item => (integer = item) >= 0,
            _ => false
        };
    }

    private static long IntegerMaximum(string key) => key switch
    {
        "port" => 65_535,
        "queue_depth" => 64,
        "source_chars" => 12_000,
        "result_chars" => 50_000,
        "metadata_rejected_count" => 10_000,
        _ => 3_600_000
    };

    private static bool IsSafeVersion(string key, string value)
    {
        var max = key == "browser_version" ? 512 : 64;
        return value.Length <= max && PrintableAsciiRegex().IsMatch(value);
    }

    private static bool ContainsSensitiveShape(string value) =>
        value.Length > 512 || value.Contains('\r') || value.Contains('\n') ||
        SensitiveShapeRegex().IsMatch(value);

    private static bool IsIdentifier(string value, int maxLength) =>
        value.Length <= maxLength && IdentifierRegex().IsMatch(value);

    private static bool TryReadSafeString(JsonElement root, string key, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(key, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }
        value = element.GetString() ?? string.Empty;
        return !ContainsSensitiveShape(value);
    }

    private static bool TryReadSafeIdentifier(JsonElement root, string key, out string value) =>
        TryReadSafeString(root, key, out value) && IsIdentifier(value, 64);

    [GeneratedRegex("^[a-z0-9][a-z0-9_.-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCodeRegex();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_.+`]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ExceptionRegex();

    [GeneratedRegex("^[a-f0-9]{64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HashRegex();

    [GeneratedRegex("^[\\x20-\\x7e]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PrintableAsciiRegex();

    [GeneratedRegex("(?i)(https?://|file://|text=|authorization|bearer\\s|cookie|password|access_token|refresh_token|clipboard|[a-z]:\\\\users\\\\|[\\w.+-]+@[\\w.-]+\\.[a-z]{2,})", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveShapeRegex();
}
