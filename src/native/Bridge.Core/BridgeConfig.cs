using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class BridgeConfig
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 4;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("selected_provider")]
    public string SelectedProvider { get; set; } = BridgeConstants.GoogleTranslateWebProviderId;

    [JsonPropertyName("source_language")]
    public string SourceLanguage { get; set; } = BridgeConstants.SourceLanguage;

    [JsonPropertyName("target_language")]
    public string TargetLanguage { get; set; } = BridgeConstants.TargetLanguage;

    [JsonPropertyName("failure_policy")]
    public string FailurePolicy { get; set; } = "block";

    [JsonPropertyName("automatic_fallback")]
    public AutomaticFallbackSection AutomaticFallback { get; set; } = new();

    [JsonPropertyName("handy")]
    public HandySection Handy { get; set; } = new();

    [JsonPropertyName("start_with_windows")]
    public bool StartWithWindows { get; set; }

    [JsonPropertyName("bridge")]
    public BridgeSection Bridge { get; set; } = new();

    [JsonPropertyName("notifications")]
    public NotificationsSection Notifications { get; set; } = new();

    [JsonPropertyName("diagnostics")]
    public DiagnosticsSection Diagnostics { get; set; } = new();

    [JsonPropertyName("extension")]
    public ExtensionSection Extension { get; set; } = new();

    [JsonPropertyName("google_translate_web")]
    public GoogleTranslateWebSection GoogleTranslateWeb { get; set; } = new();

    [JsonPropertyName("chromium_local")]
    public ChromiumLocalSection ChromiumLocal { get; set; } = new();

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static BridgeConfig CreateDefault() => new();

    public void Validate()
    {
        if (SchemaVersion != 4)
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Unsupported schema_version {SchemaVersion}.");
        }

        if (SourceLanguage != BridgeConstants.SourceLanguage || TargetLanguage != BridgeConstants.TargetLanguage)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "This product build supports only ru -> en.");
        }

        if (FailurePolicy != "block")
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Translated dictation must use failure_policy 'block'.");
        }

        if (!TranslationProviders.IsProviderId(SelectedProvider))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Invalid selected provider.");
        }

        if (AutomaticFallback.Enabled || AutomaticFallback.Order.Length != 0)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Automatic provider fallback must be disabled and empty.");
        }

        ValidateBridge();
        ValidateHandy();
        ValidateWebProvider();

        if (Diagnostics.ContentLogging || Diagnostics.TraceLevel != "metadata")
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Diagnostics must remain metadata-only.");
        }

        if (Diagnostics.RetentionDays is < 0 or > 365)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Diagnostics retention must be 0..365 days.");
        }

        if (Extension.Id != BridgeConstants.ExtensionId || Extension.Origin != BridgeConstants.ExtensionOrigin)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Extension identity must match the compiled allowlist.");
        }
    }

    private void ValidateBridge()
    {
        if (Bridge.Host != IPAddress.Loopback.ToString())
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Bridge host must be 127.0.0.1.");
        }

        if (Bridge.Port is < 0 or > 65535)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Port is outside TCP range.");
        }

        if (Bridge.RequestTimeoutMs is < 1000 or > 60000)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Request timeout must be 1000..60000 ms.");
        }

        if (Bridge.QueueLimit is < 1 or > 5)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Web queue limit must be 1..5.");
        }

        if (Bridge.HttpConcurrencyLimit is < 1 or > 32)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "HTTP concurrency limit must be 1..32.");
        }

        if (Bridge.MaxBodyBytes is < 1024 or > 1_048_576 || Bridge.MaxHeaderBytes is < 1024 or > 65_536)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "HTTP body/header limits are invalid.");
        }

        if (Bridge.MaxSourceChars is < 1 or > 12_000)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Source limit must be 1..12000 characters.");
        }

        if (Bridge.ModelId != BridgeConstants.SelectedModelId)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Bridge model_id must be the selected-provider virtual model.");
        }
    }

    private void ValidateHandy()
    {
        if (Handy.ModelId != BridgeConstants.SelectedModelId)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Handy model_id must be the selected-provider virtual model.");
        }

        if (Handy.Prompt != "${output}")
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Handy prompt must be exactly ${output}.");
        }

        if (!Handy.OrdinaryHotkeyPreserve || string.IsNullOrWhiteSpace(Handy.TranslatedHotkeyRequested))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Ordinary dictation must be preserved and a translated hotkey requested.");
        }
        try
        {
            _ = HandyHotkeyBinding.Parse(Handy.TranslatedHotkeyRequested);
            if (Handy.TranslatedHotkeyEffective is not null)
            {
                _ = HandyHotkeyBinding.Parse(Handy.TranslatedHotkeyEffective);
            }
        }
        catch (BridgeException ex)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Handy translated hotkey is invalid.", ex);
        }
    }

    private void ValidateWebProvider()
    {
        var web = GoogleTranslateWeb;
        if (web.TransportRoute != "isolated_edge_playwright" || web.EdgeChannel != "msedge")
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Google Translate Web must use isolated Edge channel msedge.");
        }

        if (!web.Headless || web.ContextPolicy != "non_persistent")
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Google Translate Web must be headless with a non-persistent context.");
        }

        if (web.InputStrategy != "browser_input")
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Production Google Translate Web input must be browser_input.");
        }

        if (web.StabilizationMs is < 250 or > 5000 || web.MaxSafeRecoveryAttempts is < 0 or > 1)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Web stabilization or recovery limit is invalid.");
        }

        if (web.ContextRecycleRequests is < 1 or > 500 || web.IdleShutdownSeconds is < 15 or > 3600)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Web context lifecycle limits are invalid.");
        }

        if (web.MeasuredSourceLimit < 1 || web.MeasuredSourceLimit > Bridge.MaxSourceChars)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Web measured source limit exceeds the bridge source limit.");
        }
    }

    public static BridgeConfig LoadOrCreate(string configPath)
    {
        if (!File.Exists(configPath))
        {
            var created = CreateDefault();
            created.Validate();
            SaveAtomic(configPath, created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(configPath);
            RejectDuplicateFields(json);
            var root = JsonNode.Parse(json) as JsonObject
                       ?? throw new BridgeException("CONFIGURATION_INVALID", "Configuration must be a JSON object.");
            var version = root["schema_version"]?.GetValue<int>()
                          ?? throw new BridgeException("CONFIGURATION_INVALID", "Configuration schema_version is missing.");
            if (version is >= 1 and <= 3)
            {
                ValidateLegacyShape(root);
                return MigrateLegacy(configPath, root, version);
            }

            var parsed = JsonSerializer.Deserialize<BridgeConfig>(json, JsonOptions)
                         ?? throw new BridgeException("CONFIGURATION_INVALID", "Configuration file is empty.");
            parsed.Validate();
            if (parsed.GoogleTranslateWeb.IdleShutdownSeconds == GoogleTranslateWebSection.LegacyDefaultIdleShutdownSeconds)
            {
                parsed.GoogleTranslateWeb.IdleShutdownSeconds = GoogleTranslateWebSection.DefaultIdleShutdownSeconds;
                parsed.Validate();
                SaveAtomic(configPath, parsed);
            }
            return parsed;
        }
        catch (JsonException ex)
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Configuration JSON validation failed: {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Configuration field has an invalid type: {ex.Message}", ex);
        }
    }

    private static BridgeConfig MigrateLegacy(string configPath, JsonObject legacy, int version)
    {
        var migrated = CreateDefault();
        migrated.Enabled = ReadBool(legacy, "enabled") ?? migrated.Enabled;
        migrated.SelectedProvider = ReadString(legacy, "selected_provider") ?? migrated.SelectedProvider;
        migrated.SourceLanguage = ReadString(legacy, "source_language") ?? migrated.SourceLanguage;
        migrated.TargetLanguage = ReadString(legacy, "target_language") ?? migrated.TargetLanguage;
        migrated.StartWithWindows = ReadBool(legacy, "start_with_windows") ?? migrated.StartWithWindows;

        if (legacy["bridge"] is JsonObject bridge)
        {
            migrated.Bridge.Host = ReadString(bridge, "host") ?? migrated.Bridge.Host;
            migrated.Bridge.Port = ReadInt(bridge, "port") ?? migrated.Bridge.Port;
            migrated.Bridge.RequestTimeoutMs = ReadInt(bridge, "request_timeout_ms") ?? migrated.Bridge.RequestTimeoutMs;
            migrated.Bridge.QueueLimit = Math.Min(ReadInt(bridge, "queue_limit") ?? migrated.Bridge.QueueLimit, 5);
            migrated.Bridge.MaxBodyBytes = ReadInt(bridge, "max_body_bytes") ?? migrated.Bridge.MaxBodyBytes;
            migrated.Bridge.MaxSourceChars = Math.Min(ReadInt(bridge, "max_source_chars") ?? migrated.Bridge.MaxSourceChars, 12_000);
        }

        if (legacy["handy"] is JsonObject handy)
        {
            migrated.Handy.OrdinaryHotkeyPreserve = ReadBool(handy, "ordinary_hotkey_preserve") ?? true;
            migrated.Handy.TranslatedHotkeyRequested = ReadString(handy, "translated_hotkey_requested") ?? "Alt+Space";
            migrated.Handy.TranslatedHotkeyEffective = ReadString(handy, "translated_hotkey_effective");
        }

        if (legacy["diagnostics"] is JsonObject diagnostics)
        {
            migrated.Diagnostics.RetentionDays = ReadInt(diagnostics, "retention_days") ?? migrated.Diagnostics.RetentionDays;
        }

        if (legacy["google_translate_web"] is JsonObject web)
        {
            migrated.GoogleTranslateWeb.StabilizationMs = ReadInt(web, "stabilization_ms") ?? migrated.GoogleTranslateWeb.StabilizationMs;
            migrated.GoogleTranslateWeb.MaxSafeRecoveryAttempts = Math.Min(ReadInt(web, "max_safe_recovery_attempts") ?? migrated.GoogleTranslateWeb.MaxSafeRecoveryAttempts, 1);
            migrated.GoogleTranslateWeb.MeasuredSourceLimit = Math.Min(
                ReadInt(web, "measured_source_limit") ?? migrated.Bridge.MaxSourceChars,
                migrated.Bridge.MaxSourceChars);
        }

        if (legacy["chromium_local"] is JsonObject local)
        {
            migrated.ChromiumLocal.InitializeOnStart = ReadBool(local, "initialize_on_start") ?? false;
        }

        migrated.SchemaVersion = 4;
        migrated.FailurePolicy = "block";
        migrated.AutomaticFallback = new AutomaticFallbackSection();
        migrated.Bridge.ModelId = BridgeConstants.SelectedModelId;
        migrated.Handy.ModelId = BridgeConstants.SelectedModelId;
        migrated.Handy.Prompt = "${output}";
        migrated.GoogleTranslateWeb.RouteEvidenceId = null;
        migrated.Validate();

        var backupPath = $"{configPath}.schema{version}.{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}.bak";
        File.Copy(configPath, backupPath, overwrite: false);
        SaveAtomic(configPath, migrated);
        return migrated;
    }

    public static void SaveAtomic(string configPath, BridgeConfig config)
    {
        config.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(configPath) ?? ".");
        var temp = configPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonOptions));
        if (File.Exists(configPath))
        {
            File.Replace(temp, configPath, configPath + ".bak", ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temp, configPath);
        }
    }

    private static string? ReadString(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<string>(out var parsed) ? parsed : null;

    private static bool? ReadBool(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<bool>(out var parsed) ? parsed : null;

    private static int? ReadInt(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<int>(out var parsed) ? parsed : null;

    private static void RejectDuplicateFields(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        RejectDuplicateFields(document.RootElement, "configuration");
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
                    throw new BridgeException("CONFIGURATION_INVALID", $"Duplicate configuration field '{path}.{property.Name}'.");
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

    private static void ValidateLegacyShape(JsonObject root)
    {
        RequireKnownKeys(root, "configuration",
        [
            "schema_version", "enabled", "selected_provider", "source_language", "target_language", "failure_policy",
            "automatic_fallback", "handy", "start_with_windows", "launch_chrome_runtime", "bridge", "notifications",
            "diagnostics", "extension", "google_translate_web", "chromium_local"
        ]);
        RequireOptionalKind(root, "enabled", JsonValueKind.True, JsonValueKind.False);
        RequireOptionalKind(root, "selected_provider", JsonValueKind.String);
        RequireOptionalKind(root, "source_language", JsonValueKind.String);
        RequireOptionalKind(root, "target_language", JsonValueKind.String);
        RequireOptionalKind(root, "failure_policy", JsonValueKind.String);
        RequireOptionalKind(root, "start_with_windows", JsonValueKind.True, JsonValueKind.False);
        RequireOptionalKind(root, "launch_chrome_runtime", JsonValueKind.True, JsonValueKind.False);

        ValidateLegacyObject(root, "automatic_fallback", ["enabled", "order"], node =>
        {
            RequireOptionalKind(node, "enabled", JsonValueKind.True, JsonValueKind.False);
            RequireOptionalStringArray(node, "order");
        });
        ValidateLegacyObject(root, "handy",
            ["model_id", "prompt", "ordinary_hotkey_preserve", "translated_hotkey_requested", "translated_hotkey_effective"],
            node =>
            {
                RequireOptionalKind(node, "model_id", JsonValueKind.String);
                RequireOptionalKind(node, "prompt", JsonValueKind.String);
                RequireOptionalKind(node, "ordinary_hotkey_preserve", JsonValueKind.True, JsonValueKind.False);
                RequireOptionalKind(node, "translated_hotkey_requested", JsonValueKind.String, JsonValueKind.Null);
                RequireOptionalKind(node, "translated_hotkey_effective", JsonValueKind.String, JsonValueKind.Null);
            });
        ValidateLegacyObject(root, "bridge",
            ["host", "port", "model_id", "request_timeout_ms", "queue_limit", "http_concurrency_limit", "max_body_bytes", "max_header_bytes", "max_source_chars"],
            node =>
            {
                RequireOptionalKind(node, "host", JsonValueKind.String);
                RequireOptionalKind(node, "model_id", JsonValueKind.String);
                foreach (var key in new[] { "port", "request_timeout_ms", "queue_limit", "http_concurrency_limit", "max_body_bytes", "max_header_bytes", "max_source_chars" })
                {
                    RequireOptionalKind(node, key, JsonValueKind.Number);
                }
            });
        ValidateLegacyObject(root, "notifications", ["errors", "state_changes"], node =>
        {
            RequireOptionalKind(node, "errors", JsonValueKind.True, JsonValueKind.False);
            RequireOptionalKind(node, "state_changes", JsonValueKind.True, JsonValueKind.False);
        });
        ValidateLegacyObject(root, "diagnostics", ["content_logging", "retention_days", "trace_level"], node =>
        {
            RequireOptionalKind(node, "content_logging", JsonValueKind.True, JsonValueKind.False);
            RequireOptionalKind(node, "retention_days", JsonValueKind.Number);
            RequireOptionalKind(node, "trace_level", JsonValueKind.String);
        });
        ValidateLegacyObject(root, "extension", ["id", "origin"], node =>
        {
            RequireOptionalKind(node, "id", JsonValueKind.String);
            RequireOptionalKind(node, "origin", JsonValueKind.String);
        });
        ValidateLegacyObject(root, "google_translate_web",
            ["enabled", "tab_mode", "auto_create_tab", "stabilization_ms", "max_safe_recovery_attempts", "transport_route", "route_evidence_id", "source_url_sanitization", "measured_source_limit"],
            node =>
            {
                foreach (var key in new[] { "enabled", "auto_create_tab", "source_url_sanitization" })
                {
                    RequireOptionalKind(node, key, JsonValueKind.True, JsonValueKind.False);
                }
                foreach (var key in new[] { "tab_mode", "transport_route" })
                {
                    RequireOptionalKind(node, key, JsonValueKind.String);
                }
                RequireOptionalKind(node, "route_evidence_id", JsonValueKind.String, JsonValueKind.Null);
                foreach (var key in new[] { "stabilization_ms", "max_safe_recovery_attempts", "measured_source_limit" })
                {
                    RequireOptionalKind(node, key, JsonValueKind.Number);
                }
            });
        ValidateLegacyObject(root, "chromium_local", ["enabled", "initialize_on_start"], node =>
        {
            RequireOptionalKind(node, "enabled", JsonValueKind.True, JsonValueKind.False);
            RequireOptionalKind(node, "initialize_on_start", JsonValueKind.True, JsonValueKind.False);
        });
    }

    private static void ValidateLegacyObject(JsonObject parent, string key, string[] allowedKeys, Action<JsonObject> validate)
    {
        if (!parent.TryGetPropertyValue(key, out var value))
        {
            return;
        }
        if (value is not JsonObject node)
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Legacy configuration field '{key}' must be an object.");
        }
        RequireKnownKeys(node, key, allowedKeys);
        validate(node);
    }

    private static void RequireKnownKeys(JsonObject node, string path, IEnumerable<string> allowedKeys)
    {
        var allowed = new HashSet<string>(allowedKeys, StringComparer.Ordinal);
        var unknown = node.Select(pair => pair.Key).FirstOrDefault(key => !allowed.Contains(key));
        if (unknown is not null)
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Unknown legacy configuration field '{path}.{unknown}'.");
        }
    }

    private static void RequireOptionalKind(JsonObject node, string key, params JsonValueKind[] allowedKinds)
    {
        if (!node.TryGetPropertyValue(key, out var value))
        {
            return;
        }
        var kind = value?.GetValueKind() ?? JsonValueKind.Null;
        if (!allowedKinds.Contains(kind))
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Legacy configuration field '{key}' has an invalid type.");
        }
        if (kind == JsonValueKind.Number && value is JsonValue jsonValue && !jsonValue.TryGetValue<int>(out _))
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Legacy configuration field '{key}' must be an integer.");
        }
    }

    private static void RequireOptionalStringArray(JsonObject node, string key)
    {
        if (!node.TryGetPropertyValue(key, out var value))
        {
            return;
        }
        if (value is not JsonArray array || array.Any(item => item is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out _)))
        {
            throw new BridgeException("CONFIGURATION_INVALID", $"Legacy configuration field '{key}' must be a string array.");
        }
    }
}

public sealed class BridgeSection
{
    [JsonPropertyName("host")]
    public string Host { get; set; } = "127.0.0.1";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 48731;

    [JsonPropertyName("model_id")]
    public string ModelId { get; set; } = BridgeConstants.SelectedModelId;

    [JsonPropertyName("request_timeout_ms")]
    public int RequestTimeoutMs { get; set; } = 30000;

    [JsonPropertyName("queue_limit")]
    public int QueueLimit { get; set; } = 5;

    [JsonPropertyName("http_concurrency_limit")]
    public int HttpConcurrencyLimit { get; set; } = 8;

    [JsonPropertyName("max_body_bytes")]
    public int MaxBodyBytes { get; set; } = 65536;

    [JsonPropertyName("max_header_bytes")]
    public int MaxHeaderBytes { get; set; } = 16384;

    [JsonPropertyName("max_source_chars")]
    public int MaxSourceChars { get; set; } = 12000;
}

public sealed class AutomaticFallbackSection
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("order")]
    public string[] Order { get; set; } = [];
}

public sealed class HandySection
{
    [JsonPropertyName("model_id")]
    public string ModelId { get; set; } = BridgeConstants.SelectedModelId;

    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = "${output}";

    [JsonPropertyName("ordinary_hotkey_preserve")]
    public bool OrdinaryHotkeyPreserve { get; set; } = true;

    [JsonPropertyName("translated_hotkey_requested")]
    public string? TranslatedHotkeyRequested { get; set; } = "Alt+Space";

    [JsonPropertyName("translated_hotkey_effective")]
    public string? TranslatedHotkeyEffective { get; set; }
}

public sealed class NotificationsSection
{
    [JsonPropertyName("errors")]
    public bool Errors { get; set; } = true;

    [JsonPropertyName("state_changes")]
    public bool StateChanges { get; set; }
}

public sealed class DiagnosticsSection
{
    [JsonPropertyName("content_logging")]
    public bool ContentLogging { get; set; }

    [JsonPropertyName("retention_days")]
    public int RetentionDays { get; set; } = 14;

    [JsonPropertyName("trace_level")]
    public string TraceLevel { get; set; } = "metadata";
}

public sealed class ExtensionSection
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = BridgeConstants.ExtensionId;

    [JsonPropertyName("origin")]
    public string Origin { get; set; } = BridgeConstants.ExtensionOrigin;
}

public sealed class GoogleTranslateWebSection
{
    public const int LegacyDefaultIdleShutdownSeconds = 120;
    public const int DefaultIdleShutdownSeconds = 3600;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("transport_route")]
    public string TransportRoute { get; set; } = "isolated_edge_playwright";

    [JsonPropertyName("edge_channel")]
    public string EdgeChannel { get; set; } = "msedge";

    [JsonPropertyName("headless")]
    public bool Headless { get; set; } = true;

    [JsonPropertyName("context_policy")]
    public string ContextPolicy { get; set; } = "non_persistent";

    [JsonPropertyName("input_strategy")]
    public string InputStrategy { get; set; } = "browser_input";

    [JsonPropertyName("stabilization_ms")]
    public int StabilizationMs { get; set; } = 650;

    [JsonPropertyName("max_safe_recovery_attempts")]
    public int MaxSafeRecoveryAttempts { get; set; } = 1;

    [JsonPropertyName("context_recycle_requests")]
    public int ContextRecycleRequests { get; set; } = 50;

    [JsonPropertyName("idle_shutdown_seconds")]
    public int IdleShutdownSeconds { get; set; } = DefaultIdleShutdownSeconds;

    [JsonPropertyName("feature_flag")]
    public bool FeatureFlag { get; set; } = true;

    [JsonPropertyName("kill_switch")]
    public bool KillSwitch { get; set; }

    [JsonPropertyName("route_evidence_id")]
    public string? RouteEvidenceId { get; set; }

    [JsonPropertyName("measured_source_limit")]
    public int MeasuredSourceLimit { get; set; } = 12000;
}

public sealed class ChromiumLocalSection
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("initialize_on_start")]
    public bool InitializeOnStart { get; set; }
}
