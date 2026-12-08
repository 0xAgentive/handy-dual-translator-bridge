using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record SupportBundlePreview(
    IReadOnlyList<string> IncludedEntries,
    IReadOnlyList<string> ExcludedCategories,
    int FilteredLogRecords,
    int RejectedLogRecords)
{
    public string ToUserTextRu() =>
        $"Будут включены только:\n- {string.Join("\n- ", IncludedEntries)}\n\n" +
        $"Отфильтрованных записей журнала: {FilteredLogRecords}; отклонённых: {RejectedLogRecords}.\n\n" +
        $"Всегда исключены:\n- {string.Join("\n- ", ExcludedCategories)}";
}

public static partial class SupportBundle
{
    private static readonly string[] IncludedEntries =
    [
        "preview.json",
        "config.summary.json",
        "runtime.summary.json",
        "logs/bridge.filtered.jsonl"
    ];
    private static readonly string[] ExcludedCategories =
    [
        "тексты диктовки и перевода",
        "аудио и буфер обмена",
        "токены, cookies и данные аккаунтов",
        "профили и контексты браузера",
        "история Handy и необработанные журналы",
        "acceptance run records и защищённые rollback backups",
        "скриншоты с пользовательским текстом"
    ];

    public static SupportBundlePreview CreatePreview(BridgePaths paths)
    {
        var (_, accepted, rejected) = FilterLogs(Path.Combine(paths.LogDirectory, "bridge.jsonl"));
        return new SupportBundlePreview(IncludedEntries, ExcludedCategories, accepted, rejected);
    }

    public static string Export(BridgePaths paths, BridgeConfig config, RuntimeSnapshot snapshot)
    {
        Directory.CreateDirectory(paths.SupportBundleDirectory);
        var (filteredLog, accepted, rejected) = FilterLogs(Path.Combine(paths.LogDirectory, "bridge.jsonl"));
        var preview = new SupportBundlePreview(IncludedEntries, ExcludedCategories, accepted, rejected);
        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["config.summary.json"] = ConfigSummary(config).ToJsonString(BridgeConfig.JsonOptions),
            ["logs/bridge.filtered.jsonl"] = filteredLog,
            ["preview.json"] = PreviewJson(preview).ToJsonString(BridgeConfig.JsonOptions),
            ["runtime.summary.json"] = RuntimeSummary(snapshot).ToJsonString(BridgeConfig.JsonOptions)
        };

        foreach (var (name, content) in entries)
        {
            EnsureContentFree(name, content);
        }

        var bundlePath = Path.Combine(paths.SupportBundleDirectory, $"support-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
        using var file = new FileStream(bundlePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.SmallestSize);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
        return bundlePath;
    }

    private static (string Content, int Accepted, int Rejected) FilterLogs(string logPath)
    {
        if (!File.Exists(logPath))
        {
            return (string.Empty, 0, 0);
        }
        var accepted = 0;
        var rejected = 0;
        var output = new StringBuilder();
        foreach (var line in File.ReadLines(logPath).TakeLast(5000))
        {
            if (SafeLogger.TrySanitizeExistingLine(line, out var sanitized))
            {
                EnsureContentFree("filtered log record", sanitized);
                output.AppendLine(sanitized);
                accepted++;
            }
            else
            {
                rejected++;
            }
        }
        return (output.ToString(), accepted, rejected);
    }

    private static JsonObject ConfigSummary(BridgeConfig config) => new()
    {
        ["product_version"] = BridgeConstants.ProductVersion,
        ["schema_version"] = config.SchemaVersion,
        ["enabled"] = config.Enabled,
        ["selected_provider"] = config.SelectedProvider,
        ["source_language"] = config.SourceLanguage,
        ["target_language"] = config.TargetLanguage,
        ["failure_policy"] = config.FailurePolicy,
        ["automatic_fallback_enabled"] = config.AutomaticFallback.Enabled,
        ["bridge"] = new JsonObject
        {
            ["host"] = config.Bridge.Host,
            ["port"] = config.Bridge.Port,
            ["model_id"] = config.Bridge.ModelId,
            ["request_timeout_ms"] = config.Bridge.RequestTimeoutMs,
            ["queue_limit"] = config.Bridge.QueueLimit,
            ["http_concurrency_limit"] = config.Bridge.HttpConcurrencyLimit,
            ["max_body_bytes"] = config.Bridge.MaxBodyBytes,
            ["max_header_bytes"] = config.Bridge.MaxHeaderBytes,
            ["max_source_chars"] = config.Bridge.MaxSourceChars
        },
        ["google_translate_web"] = new JsonObject
        {
            ["enabled"] = config.GoogleTranslateWeb.Enabled,
            ["transport_route"] = config.GoogleTranslateWeb.TransportRoute,
            ["edge_channel"] = config.GoogleTranslateWeb.EdgeChannel,
            ["headless"] = config.GoogleTranslateWeb.Headless,
            ["context_policy"] = config.GoogleTranslateWeb.ContextPolicy,
            ["input_strategy"] = config.GoogleTranslateWeb.InputStrategy,
            ["feature_flag"] = config.GoogleTranslateWeb.FeatureFlag,
            ["kill_switch"] = config.GoogleTranslateWeb.KillSwitch
        },
        ["chromium_local"] = new JsonObject
        {
            ["enabled"] = config.ChromiumLocal.Enabled,
            ["initialize_on_start"] = config.ChromiumLocal.InitializeOnStart
        },
        ["diagnostics"] = new JsonObject
        {
            ["content_logging"] = false,
            ["retention_days"] = config.Diagnostics.RetentionDays,
            ["trace_level"] = "metadata"
        }
    };

    private static JsonObject RuntimeSummary(RuntimeSnapshot snapshot)
    {
        var providers = new JsonObject();
        foreach (var (providerId, provider) in snapshot.Providers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            providers[providerId] = new JsonObject
            {
                ["readiness"] = provider.Readiness,
                ["last_error_code"] = provider.LastErrorCode,
                ["warm_latency_ms"] = provider.WarmLatencyMs
            };
        }
        return new JsonObject
        {
            ["product"] = BridgeConstants.ProductName,
            ["version"] = BridgeConstants.ProductVersion,
            ["native_bridge_running"] = snapshot.NativeBridgeRunning,
            ["extension_connected"] = snapshot.ExtensionConnected,
            ["translator_state"] = snapshot.TranslatorState,
            ["queue_depth"] = snapshot.QueueDepth,
            ["last_error_code"] = snapshot.LastErrorCode,
            ["active_provider_id"] = snapshot.ActiveProviderId,
            ["extension_version"] = snapshot.ExtensionVersion,
            ["providers"] = providers
        };
    }

    private static JsonObject PreviewJson(SupportBundlePreview preview) => new()
    {
        ["schema_version"] = "1.0",
        ["included_entries"] = new JsonArray(preview.IncludedEntries.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
        ["excluded_categories"] = new JsonArray(preview.ExcludedCategories.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
        ["filtered_log_records"] = preview.FilteredLogRecords,
        ["rejected_log_records"] = preview.RejectedLogRecords,
        ["content_policy"] = "metadata_only"
    };

    private static void EnsureContentFree(string name, string content)
    {
        if (ForbiddenContentRegex().IsMatch(content))
        {
            throw new BridgeException("SUPPORT_BUNDLE_CONTENT_REJECTED", $"Support bundle entry '{name}' failed the content/secret scan.");
        }
    }

    [GeneratedRegex("(?i)(https?://|file://|text=|\\\"(?:source_text|translated_text|transcript|audio|clipboard|authorization|cookie|password|access_token|refresh_token)\\\"\\s*:|[a-z]:\\\\users\\\\|[\\w.+-]+@[\\w.-]+\\.[a-z]{2,})", RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenContentRegex();
}
