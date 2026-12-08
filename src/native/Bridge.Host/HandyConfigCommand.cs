using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.Host;

public static class HandyConfigCommand
{
    private static readonly JsonSerializerOptions OutputOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                throw new BridgeException("INVALID_REQUEST", "Missing handy-config command.");
            }

            var command = args[0];
            var options = ParseOptions(args[1..]);
            return command switch
            {
                "analyze" => Analyze(options),
                "apply" => await ApplyAsync(options).ConfigureAwait(false),
                "restore" => Restore(options),
                _ => throw new BridgeException("INVALID_REQUEST", "Unknown handy-config command.")
            };
        }
        catch (BridgeException exception)
        {
            WriteOutput(new
            {
                ok = false,
                error_code = exception.ErrorCode,
                user_message_ru = ErrorCatalog.Get(exception.ErrorCode).UserMessageRu
            });
            return 10;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or HttpRequestException)
        {
            WriteOutput(new
            {
                ok = false,
                error_code = "INTERNAL_ERROR",
                exception_type = exception.GetType().Name
            });
            return 11;
        }
        catch (Exception exception)
        {
            WriteOutput(new
            {
                ok = false,
                error_code = "INTERNAL_ERROR",
                exception_type = exception.GetType().Name
            });
            return 11;
        }
    }

    private static int Analyze(IReadOnlyDictionary<string, string?> options)
    {
        RequireOnly(options, "bridge-data-dir", "settings", "hotkey", "no-hotkey");
        var context = LoadContext(options);
        var plan = HandyConfigurationTransaction.Analyze(context.Request);
        WriteOutput(new { ok = true, command = "analyze", plan });
        return plan.CanApply ? 0 : 12;
    }

    private static async Task<int> ApplyAsync(IReadOnlyDictionary<string, string?> options)
    {
        RequireOnly(
            options,
            "settings",
            "bridge-data-dir",
            "hotkey",
            "no-hotkey",
            "approved-original-sha256",
            "approved-candidate-sha256",
            "confirm-apply");
        RequireFlag(options, "confirm-apply");
        var approvedOriginal = RequireValue(options, "approved-original-sha256");
        var approvedCandidate = RequireValue(options, "approved-candidate-sha256");
        var context = LoadContext(options);
        var plan = HandyConfigurationTransaction.Analyze(context.Request);
        if (!plan.CanApply)
        {
            throw new BridgeException(plan.BlockingErrorCode ?? "HANDY_CONFIGURATION_INVALID", "Handy plan is blocked.");
        }
        if (!string.Equals(plan.OriginalSha256, approvedOriginal, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(plan.CandidateSha256, approvedCandidate, StringComparison.OrdinalIgnoreCase))
        {
            throw new BridgeException("HANDY_CONFIG_CHANGED", "Approved Handy hashes do not match the current plan.");
        }
        if (File.Exists(context.Paths.HandyTransactionReceiptPath))
        {
            throw new BridgeException("HANDY_TRANSACTION_FAILED", "An active Handy transaction receipt already exists.");
        }

        await CheckEndpointAsync(context.Config, context.Token).ConfigureAwait(false);
        HandyConfigurationApplyResult? applied = null;
        var previousHotkey = context.Config.Handy.TranslatedHotkeyEffective;
        try
        {
            applied = HandyConfigurationTransaction.Apply(context.Request, plan);
            await CheckEndpointAsync(context.Config, context.Token).ConfigureAwait(false);
            if (context.Hotkey is not null)
            {
                context.Config.Handy.TranslatedHotkeyEffective = context.Hotkey;
                BridgeConfig.SaveAtomic(context.Paths.ConfigPath, context.Config);
            }
            HandyTransactionReceiptStore.Save(
                context.Paths.HandyTransactionReceiptPath,
                applied,
                previousHotkey,
                context.Hotkey);
            var readiness = new ProductReadinessTracker(context.Paths.ProductReadinessPath);
            readiness.RecordHandyConfiguration(applied.AppliedSha256, context.Hotkey is not null);
            WriteOutput(new
            {
                ok = true,
                command = "apply",
                result = applied,
                receipt_path = context.Paths.HandyTransactionReceiptPath,
                hotkey_configured_not_tested = context.Hotkey
            });
            return 0;
        }
        catch (Exception applyError) when (applied is not null)
        {
            try
            {
                HandyConfigurationTransaction.Restore(
                    applied.SettingsPath,
                    applied.BackupPath,
                    applied.OriginalSha256,
                    applied.AppliedSha256);
                new ProductReadinessTracker(context.Paths.ProductReadinessPath).RecordRestore();
                context.Config.Handy.TranslatedHotkeyEffective = previousHotkey;
                BridgeConfig.SaveAtomic(context.Paths.ConfigPath, context.Config);
                if (File.Exists(context.Paths.HandyTransactionReceiptPath))
                {
                    HandyTransactionReceiptStore.ArchiveRestored(context.Paths.HandyTransactionReceiptPath);
                }
            }
            catch (Exception restoreError)
            {
                throw new BridgeException(
                    "HANDY_RESTORE_FAILED",
                    "Handy CLI apply failed and rollback could not be fully verified.",
                    new AggregateException(applyError, restoreError));
            }
            throw applyError is BridgeException bridge
                ? bridge
                : new BridgeException("HANDY_TRANSACTION_FAILED", "Handy CLI apply failed and was rolled back.", applyError);
        }
    }

    private static int Restore(IReadOnlyDictionary<string, string?> options)
    {
        RequireOnly(options, "bridge-data-dir", "confirm-restore");
        RequireFlag(options, "confirm-restore");
        var paths = ResolvePaths(options);
        RequireExistingBridgeState(paths);
        var config = BridgeConfig.LoadOrCreate(paths.ConfigPath);
        var receipt = HandyTransactionReceiptStore.Load(paths.HandyTransactionReceiptPath)
                      ?? throw new BridgeException("HANDY_RESTORE_FAILED", "No active Handy transaction receipt exists.");
        var result = HandyConfigurationTransaction.Restore(
            receipt.SettingsPath,
            receipt.BackupPath,
            receipt.OriginalSha256,
            receipt.AppliedSha256);
        new ProductReadinessTracker(paths.ProductReadinessPath).RecordRestore();
        config.Handy.TranslatedHotkeyEffective = receipt.PreviousTranslatedHotkey;
        BridgeConfig.SaveAtomic(paths.ConfigPath, config);
        HandyTransactionReceiptStore.ArchiveRestored(paths.HandyTransactionReceiptPath);
        WriteOutput(new { ok = true, command = "restore", result });
        return 0;
    }

    private static CommandContext LoadContext(IReadOnlyDictionary<string, string?> options)
    {
        var paths = ResolvePaths(options);
        RequireExistingBridgeState(paths);
        var config = BridgeConfig.LoadOrCreate(paths.ConfigPath);
        var token = new SecretStore(paths.SecretPath).LoadOrCreateBearerToken();
        var settingsPath = options.TryGetValue("settings", out var configuredPath) && configuredPath is not null
            ? configuredPath
            : HandyEnvironment.SettingsPath;
        var noHotkey = options.ContainsKey("no-hotkey");
        if (noHotkey && options.ContainsKey("hotkey"))
        {
            throw new BridgeException("INVALID_REQUEST", "--hotkey and --no-hotkey are mutually exclusive.");
        }
        var hotkey = noHotkey
            ? null
            : NormalizeHotkey(options.TryGetValue("hotkey", out var requestedHotkey) && requestedHotkey is not null
                ? requestedHotkey
                : config.Handy.TranslatedHotkeyEffective ?? config.Handy.TranslatedHotkeyRequested ?? "Alt+Space");
        var endpoint = $"http://127.0.0.1:{config.Bridge.Port}/v1";
        var request = new HandyConfigurationRequest(
            settingsPath,
            endpoint,
            token,
            BridgeConstants.SelectedModelId,
            effectiveTranslatedHotkey: hotkey);
        return new CommandContext(paths, config, token, hotkey, request);
    }

    private static void RequireExistingBridgeState(BridgePaths paths)
    {
        if (!File.Exists(paths.ConfigPath) || !File.Exists(paths.SecretPath))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Bridge config and DPAPI secret must already exist.");
        }
    }

    private static BridgePaths ResolvePaths(IReadOnlyDictionary<string, string?> options) =>
        options.TryGetValue("bridge-data-dir", out var dataDirectory) && !string.IsNullOrWhiteSpace(dataDirectory)
            ? Paths.FromDataDirectory(dataDirectory)
            : Paths.GetDefault();

    private static async Task CheckEndpointAsync(BridgeConfig config, string token)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{config.Bridge.Port}/v1/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new BridgeException("BRIDGE_AUTH_FAILED", "Bridge endpoint self-test failed.");
        }
        var root = JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        var models = root?["data"]?.AsArray();
        if (models is null || !models.OfType<JsonObject>()
                .Any(model => model["id"]?.GetValue<string>() == BridgeConstants.SelectedModelId))
        {
            throw new BridgeException("HANDY_POSTPROCESS_CONTRACT_UNSUPPORTED", "Bridge endpoint is missing the selected-provider model.");
        }
    }

    private static Dictionary<string, string?> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            if (!option.StartsWith("--", StringComparison.Ordinal) || option.Length < 3)
            {
                throw new BridgeException("INVALID_REQUEST", "Invalid handy-config option.");
            }
            var name = option[2..];
            string? value = null;
            if (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[++index];
            }
            if (!options.TryAdd(name, value))
            {
                throw new BridgeException("INVALID_REQUEST", "Duplicate handy-config option.");
            }
        }
        return options;
    }

    private static void RequireOnly(IReadOnlyDictionary<string, string?> options, params string[] allowed)
    {
        var allowedSet = allowed.ToHashSet(StringComparer.Ordinal);
        if (options.Keys.Any(option => !allowedSet.Contains(option)))
        {
            throw new BridgeException("INVALID_REQUEST", "Unknown handy-config option.");
        }
    }

    private static string RequireValue(IReadOnlyDictionary<string, string?> options, string name)
    {
        if (!options.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new BridgeException("INVALID_REQUEST", $"Missing --{name} value.");
        }
        return value;
    }

    private static void RequireFlag(IReadOnlyDictionary<string, string?> options, string name)
    {
        if (!options.TryGetValue(name, out var value) || value is not null)
        {
            throw new BridgeException("INVALID_REQUEST", $"--{name} confirmation flag is required.");
        }
    }

    private static string NormalizeHotkey(string value) =>
        HandyHotkeyBinding.Parse(value).Canonical;

    private static void WriteOutput<T>(T value) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(value, OutputOptions));

    private sealed class CommandContext
    {
        public CommandContext(
            BridgePaths paths,
            BridgeConfig config,
            string token,
            string? hotkey,
            HandyConfigurationRequest request)
        {
            Paths = paths;
            Config = config;
            Token = token;
            Hotkey = hotkey;
            Request = request;
        }

        public BridgePaths Paths { get; }
        public BridgeConfig Config { get; }
        public string Token { get; }
        public string? Hotkey { get; }
        public HandyConfigurationRequest Request { get; }

        public override string ToString() => "CommandContext(Token=[redacted])";
    }
}
