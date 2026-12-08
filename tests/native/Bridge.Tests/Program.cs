using System.Net;
using System.Net.Http.Headers;
using System.IO.Compression;
using System.Buffers.Binary;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;
using HandyLocalChromeTranslatorBridge.Host;
using HandyLocalChromeTranslatorBridge.WebAutomation;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static async Task<int> Main()
    {
        await Run("config defaults validate", TestConfigDefaults);
        await Run("config schema v4 exactly matches runtime shape", TestConfigSchemaMatchesRuntime);
        await Run("config v4 rejects unknown and duplicate fields", TestConfigStrictFields);
        await Run("config upgrades the legacy Google warm-runtime default", TestConfigPerformanceDefaultMigration);
        await Run("config rejects production url_query input", TestConfigRejectsUrlQuery);
        await Run("Handy hotkey grammar is canonical strict and conflict-safe", TestHandyHotkeyGrammar);
        await Run("config v1-v3 migrations are atomic and fail closed", TestConfigMigrations);
        await Run("handy plan is fail closed and redacts secrets", TestHandyConfigurationPlan);
        await Run("handy transaction applies and restores byte exactly", TestHandyConfigurationApplyRestore);
        await Run("handy transaction rejects unpatched and malformed settings", TestHandyConfigurationStrictness);
        await Run("handy transaction rejects changed settings", TestHandyConfigurationToctou);
        await Run("product readiness is persistent and proof gated", TestProductReadiness);
        await Run("acceptance HMAC v2 preserves boundaries and is session keyed", TestAcceptanceFingerprint);
        await Run("objective readback preserves exact appended delta", TestObjectiveReadbackExactDelta);
        await Run("objective readback distinguishes zero and duplicate insertion", TestObjectiveReadbackCounts);
        await Run("external target policy binds process and observer", TestExternalTargetPolicy);
        await Run("local textarea harness is loopback exact and private", TestLocalTextareaHarness);
        await Run("failure UI witness requires exact Handy overlay and enabled recovery", TestFailureUiWitnessPolicy);
        await Run("owner P0 evaluator rejects manual stale and hash-spoofed evidence", TestOwnerP0GateEvaluatorAdversarial);
        await Run("acceptance runtime is authenticated bounded and one-case scoped", TestAcceptanceRuntime);
        await Run("Handy acceptance telemetry rejects spoofed duplicate and late authority", TestHandyAcceptanceTelemetryIntegrity);
        await Run("acceptance pipe is current-user metadata only", TestAcceptancePipe);
        await Run("acceptance protocol rejects duplicate fields and invalid payload types", TestAcceptanceProtocolStrictness);
        await Run("acceptance run schema exactly matches runtime shape", TestAcceptanceRunSchema);
        await Run("acceptance authority schemas are strict JSON and match runtime shapes", TestAcceptanceAuthoritySchemas);
        await Run("acceptance evidence is immutable content-free and hashed", TestAcceptanceEvidenceWriter);
        await Run("acceptance report derives all gates from hashed run records", TestAcceptanceReportWriter);
        await Run("handy transaction receipt is strict and content free", TestHandyTransactionReceipt);
        await Run("handy recovery CLI is dry-run first and redacted", TestHandyRecoveryCli);
        await Run("legacy data migration is copy only and fail closed", TestLegacyDataMigration);
        await Run("token generation and redaction", TestTokenGeneration);
        await Run("logger enforces metadata allowlist", TestLoggerAllowlist);
        await Run("support bundle filters logs and exposes preview", TestSupportBundlePrivacy);
        await Run("web normalization preserves semantic Unicode and binds runtime", TestWebUnicodeAndRuntimeIdentity);
        await Run("web provider closes isolated Edge after idle timeout", TestWebProviderIdleShutdown);
        await Run("web provider serializes startup prewarm with translation", TestWebProviderSerializesPrewarm);
        await Run("web provider keeps protected route ready while isolated Edge is idle", TestWebProviderRouteEvidenceReadiness);
        await Run("isolated context close remains reusable after an empty close", TestIsolatedContextCloseGate);
        await Run("isolated context recycle keeps the Edge runtime warm", TestIsolatedContextRecycleKeepsRuntime);
        await Run("native framing utf8", TestNativeFraming);
        await Run("native framing can relay deserialized envelopes", TestNativeFramingRelayEnvelope);
        await Run("native protocol rejects unknown and duplicate fields", TestNativeProtocolStrictFields);
        await Run("native protocol validates result provenance", TestNativeProtocolResultProvenance);
        await Run("native protocol schema v2 exactly matches runtime messages", TestNativeProtocolSchemaMatchesRuntime);
        await Run("native framing rejects malformed lengths", TestNativeFramingRejectsMalformed);
        await Run("native discovery and handshake are authenticated", TestNativeDiscoveryAndHandshake);
        await Run("native host hub initializes translates and fails pending on disconnect", async () =>
        {
            for (var repetition = 0; repetition < 8; repetition++)
            {
                await TestNativeHostHubLifecycle();
            }
        });
        await Run("state machine terminal safety", TestStateMachine);
        await Run("terminal cache is bounded ttl lru", TestTerminalCache);
        await Run("coordinator web queue is bounded fifo", TestCoordinatorBoundedFifo);
        await Run("coordinator cancellation rejects late and replayed results", TestCoordinatorCancellation);
        await Run("protected spans restore", TestProtectedSpans);
        await Run("protected spans restore tolerant placeholder", TestProtectedSpanTolerantRestore);
        await Run("protected spans detect corruption", TestProtectedSpanCorruption);
        await Run("http models requires auth", TestHttpModelsRequiresAuth);
        await Run("http models success", TestHttpModelsSuccess);
        await Run("http health is minimal and readiness is authenticated", TestHttpHealthAndReadiness);
        await Run("http global readiness requires the complete user flow", TestHttpGlobalReadiness);
        await Run("http admission is bounded", TestHttpAdmissionBounded);
        await Run("http deadline cancels provider work", TestHttpDeadlineCancellation);
        await Run("http enforces header and json contracts", TestHttpLimitsAndStrictJson);
        await Run("http chat success", TestHttpChatSuccess);
        await Run("http acceptance fault is correlated and bypasses provider", TestHttpAcceptanceFault);
        await Run("http direct models select providers", TestHttpDirectModelsSelectProviders);
        await Run("http legacy model alias is hidden but accepted", TestHttpLegacyAlias);
        await Run("provider provenance mismatch is rejected", TestProviderProvenanceMismatch);
        await Run("http chat rejects empty", TestHttpChatRejectsEmpty);
        await Run("http chat rejects unsupported model", TestHttpChatRejectsUnsupportedModel);
        await Run("http chat rejects multiple user messages", TestHttpChatRejectsMultipleUserMessages);
        await Run("error catalog has required codes", TestErrorCatalog);
        await Run("native host manifest origin is exact", TestNativeHostConstants);

        Console.WriteLine($"passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static Task Run(string name, Func<Task> test) => RunInternal(name, test);

    private static async Task RunInternal(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Task TestConfigDefaults()
    {
        var config = BridgeConfig.CreateDefault();
        config.Validate();
        Assert(config.Bridge.Host == "127.0.0.1", "host must be loopback");
        Assert(config.SchemaVersion == 4, "schema version mismatch");
        Assert(config.SelectedProvider == BridgeConstants.GoogleTranslateWebProviderId, "default provider mismatch");
        Assert(config.FailurePolicy == "block", "default failure policy must block");
        Assert(config.Bridge.ModelId == BridgeConstants.ModelId, "model id mismatch");
        Assert(config.Handy.ModelId == BridgeConstants.SelectedModelId, "handy model id mismatch");
        Assert(config.AutomaticFallback.Enabled == false, "fallback must be disabled");
        Assert(config.GoogleTranslateWeb.IdleShutdownSeconds == GoogleTranslateWebSection.DefaultIdleShutdownSeconds,
            "Google web runtime must stay warm for the performance default");
        return Task.CompletedTask;
    }

    private static Task TestHandyHotkeyGrammar()
    {
        var expected = new[]
        {
            "alt+space",
            "ctrl+alt+space",
            "alt+shift+space",
            "ctrl+shift+space"
        };
        Assert(HandyHotkeyBinding.TranslatedCandidates.SequenceEqual(expected),
            "translated candidate order differs from the owner contract");
        Assert(HandyHotkeyBinding.Parse(" Shift + Ctrl + Space ").Canonical == "ctrl+shift+space",
            "Handy hotkey was not canonicalized to exact modifier order");
        Assert(HandyHotkeyBinding.Parse("escape").Canonical == "escape", "ordinary single-key binding was rejected");
        Assert(HandyHotkeyBinding.Parse("F24").Canonical == "f24", "supported function key was rejected");
        Throws<BridgeException>(() => HandyHotkeyBinding.Parse("ctrl++space"));
        Throws<BridgeException>(() => HandyHotkeyBinding.Parse("ctrl+ctrl+space"));
        Throws<BridgeException>(() => HandyHotkeyBinding.Parse("ctrl+not-a-key"));
        var conflict = ThrowsBridge(() => HandyHotkeyBinding.RequireDistinct("Ctrl+Space", "ctrl+space"));
        Assert(conflict.ErrorCode == "HOTKEY_CONFLICT", "equal ordinary/translated bindings were not rejected");

        var config = BridgeConfig.CreateDefault();
        config.Handy.TranslatedHotkeyRequested = "ctrl++space";
        var invalidConfig = ThrowsBridge(config.Validate);
        Assert(invalidConfig.ErrorCode == "CONFIGURATION_INVALID", "invalid configured hotkey did not fail configuration validation");
        return Task.CompletedTask;
    }

    private static Task TestConfigSchemaMatchesRuntime()
    {
        var schemaPath = FindRepositoryFile(Path.Combine("schemas", "config.schema.v4.json"));
        var aliasPath = FindRepositoryFile(Path.Combine("schemas", "config.schema.json"));
        var schema = JsonNode.Parse(File.ReadAllText(schemaPath))?.AsObject()
                     ?? throw new Exception("config schema is not an object");
        var alias = JsonNode.Parse(File.ReadAllText(aliasPath))?.AsObject()
                    ?? throw new Exception("config schema alias is not an object");
        Assert(alias["$ref"]?.GetValue<string>() == "config.schema.v4.json", "config schema alias is stale");
        var runtime = JsonSerializer.SerializeToNode(BridgeConfig.CreateDefault(), BridgeConfig.JsonOptions)?.AsObject()
                      ?? throw new Exception("runtime config did not serialize as an object");
        AssertSchemaObjectMatchesRuntime(schema, runtime, "config");
        return Task.CompletedTask;
    }

    private static Task TestTokenGeneration()
    {
        var token = SecretStore.GenerateBearerToken();
        Assert(token.Length >= 43, "token too short");
        Assert(SecretStore.Redact(token).Contains("...", StringComparison.Ordinal), "redaction missing");
        return Task.CompletedTask;
    }

    private static Task TestLoggerAllowlist()
    {
        var temp = CreateTestDirectory();
        try
        {
            var logger = new SafeLogger(temp);
            logger.Info("provider", "diagnostic", new Dictionary<string, object?>
            {
                ["request_id"] = RequestId(77),
                ["provider_id"] = BridgeConstants.GoogleTranslateWebProviderId,
                ["source_chars"] = 17,
                ["result_wait_ms"] = 650,
                ["source_text"] = "TOP_SECRET_TRANSCRIPT",
                ["browser_version"] = "qa@example.test"
            });
            var line = File.ReadAllText(logger.LogPath);
            Assert(line.Contains(RequestId(77), StringComparison.Ordinal), "allowed request id missing");
            Assert(line.Contains("\"source_chars\":17", StringComparison.Ordinal), "allowed count missing");
            Assert(line.Contains("\"result_wait_ms\":650", StringComparison.Ordinal), "allowed phase timing missing");
            Assert(line.Contains("\"metadata_rejected_count\":2", StringComparison.Ordinal), "rejected metadata count missing");
            Assert(!line.Contains("TOP_SECRET_TRANSCRIPT", StringComparison.Ordinal), "source text leaked to log");
            Assert(!line.Contains("qa@example.test", StringComparison.Ordinal), "email leaked to log");
            Assert(SafeLogger.TrySanitizeExistingLine(line.Trim(), out _), "safe line could not be revalidated");

            File.WriteAllText(logger.LogPath, new string('x', 5 * 1024 * 1024));
            logger.Info("provider", "rotation_probe");
            Assert(new FileInfo(logger.LogPath).Length < 1024, "oversized current log was not bounded");
            var archivePath = logger.LogPath + ".1";
            Assert(File.Exists(archivePath) && new FileInfo(archivePath).Length <= 4 * 1024 * 1024,
                "rotated log generation exceeded its bound");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static Task TestSupportBundlePrivacy()
    {
        var temp = CreateTestDirectory();
        try
        {
            var logs = Path.Combine(temp, "logs");
            var bundles = Path.Combine(temp, "support-bundles");
            var paths = new BridgePaths(
                temp,
                Path.Combine(temp, "config.json"),
                Path.Combine(temp, "secret.dpapi"),
                logs,
                bundles,
                Path.Combine(temp, "native-session.json"));
            var logger = new SafeLogger(logs);
            logger.Info("http", "request_received", new Dictionary<string, object?>
            {
                ["request_id"] = RequestId(78),
                ["provider_id"] = BridgeConstants.GoogleTranslateWebProviderId,
                ["source_chars"] = 24
            });
            var unsafeRecord = new JsonObject
            {
                ["timestamp"] = "2026-08-08T12:00:00Z",
                ["level"] = "info",
                ["component"] = "provider",
                ["state"] = "diagnostic",
                ["request_id"] = RequestId(79),
                ["source_text"] = "BUNDLE_SECRET_TEXT",
                ["source_chars"] = 18
            };
            File.AppendAllText(logger.LogPath,
                unsafeRecord.ToJsonString() + Environment.NewLine + "not-json-BUNDLE_SECRET_TEXT" + Environment.NewLine);

            var preview = SupportBundle.CreatePreview(paths);
            Assert(preview.FilteredLogRecords == 2, "preview filtered count mismatch");
            Assert(preview.RejectedLogRecords == 1, "preview rejected count mismatch");
            Assert(preview.ToUserTextRu().Contains("тексты диктовки", StringComparison.Ordinal), "preview exclusion disclosure missing");

            var bundlePath = SupportBundle.Export(paths, BridgeConfig.CreateDefault(), new FakeTranslatorDispatcher().Snapshot);
            using var archive = ZipFile.OpenRead(bundlePath);
            var names = archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ToArray();
            Assert(names.SequenceEqual(new[]
            {
                "config.summary.json",
                "logs/bridge.filtered.jsonl",
                "preview.json",
                "runtime.summary.json"
            }, StringComparer.Ordinal), "support bundle entries are not explicitly allowlisted");
            var content = string.Join("\n", archive.Entries.Select(ReadArchiveEntry));
            Assert(!content.Contains("BUNDLE_SECRET_TEXT", StringComparison.Ordinal), "support bundle leaked rejected content");
            Assert(!names.Contains("logs/bridge.jsonl", StringComparer.Ordinal), "raw log was included");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static Task TestConfigStrictFields()
    {
        var temp = CreateTestDirectory();
        try
        {
            var config = BridgeConfig.CreateDefault();
            var json = JsonSerializer.Serialize(config, BridgeConfig.JsonOptions);
            var unknown = JsonNode.Parse(json)!.AsObject();
            unknown["selected_providre"] = BridgeConstants.ChromiumLocalProviderId;
            var unknownPath = Path.Combine(temp, "unknown.json");
            File.WriteAllText(unknownPath, unknown.ToJsonString(BridgeConfig.JsonOptions));
            Throws<BridgeException>(() => BridgeConfig.LoadOrCreate(unknownPath));

            var duplicatePath = Path.Combine(temp, "duplicate.json");
            File.WriteAllText(duplicatePath, json.Insert(json.IndexOf('{') + 1, "\"schema_version\":4,"));
            Throws<BridgeException>(() => BridgeConfig.LoadOrCreate(duplicatePath));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static Task TestConfigPerformanceDefaultMigration()
    {
        var temp = CreateTestDirectory();
        try
        {
            var path = Path.Combine(temp, "config.json");
            var config = BridgeConfig.CreateDefault();
            config.GoogleTranslateWeb.IdleShutdownSeconds = GoogleTranslateWebSection.LegacyDefaultIdleShutdownSeconds;
            BridgeConfig.SaveAtomic(path, config);

            var upgraded = BridgeConfig.LoadOrCreate(path);
            Assert(upgraded.GoogleTranslateWeb.IdleShutdownSeconds == GoogleTranslateWebSection.DefaultIdleShutdownSeconds,
                "legacy two-minute warm runtime was not upgraded to one hour");
            Assert(File.Exists(path + ".bak"), "performance default migration did not preserve a recoverable backup");

            var backup = JsonNode.Parse(File.ReadAllText(path + ".bak"))?.AsObject();
            Assert(backup?["google_translate_web"]?["idle_shutdown_seconds"]?.GetValue<int>() ==
                   GoogleTranslateWebSection.LegacyDefaultIdleShutdownSeconds,
                "performance default migration backup did not preserve the prior value");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static Task TestConfigRejectsUrlQuery()
    {
        var config = BridgeConfig.CreateDefault();
        config.GoogleTranslateWeb.InputStrategy = "url_query";
        var error = ThrowsBridge(config.Validate);
        Assert(error.ErrorCode == "CONFIGURATION_INVALID", "url_query rejection used the wrong error");
        return Task.CompletedTask;
    }

    private static Task TestWebUnicodeAndRuntimeIdentity()
    {
        const string semantic = "семья 👨‍👩‍👧‍👦\u200C\nстрока\uFE0F";
        var decorated = "\u200B" + semantic + "\uFEFF";
        Assert(GoogleTextNormalization.NormalizeForExactComparison(decorated) == semantic,
            "ZWJ, ZWNJ, variation selector or multiline content was changed");

        var lockPath = FindRepositoryFile(Path.Combine("src", "native", "Bridge.WebAutomation", "packages.lock.json"));
        var lockHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(lockPath))).ToLowerInvariant();
        Assert(lockHash == WebRuntimeIdentity.PackagesLockSha256, "Playwright lock hash identity is stale");
        var runtime = WebRuntimeIdentity.Describe(GoogleTranslatePageDriver.DriverVersion);
        Assert(runtime.Contains($"pinned/{WebRuntimeIdentity.PinnedPackageVersion}", StringComparison.Ordinal),
            "runtime provenance omits the pinned package version");
        Assert(runtime.Contains($"lock/{lockHash}", StringComparison.Ordinal),
            "runtime provenance omits the lock hash");
        return Task.CompletedTask;
    }

    private static Task TestConfigMigrations()
    {
        var temp = CreateTestDirectory();
        try
        {
            foreach (var version in new[] { 1, 2, 3 })
            {
                var path = Path.Combine(temp, $"config-v{version}.json");
                File.WriteAllText(path, $$"""
                {
                  "schema_version": {{version}},
                  "enabled": true,
                  "source_language": "ru",
                  "target_language": "en",
                  "failure_policy": "insert_original",
                  "start_with_windows": false,
                  "bridge": {
                    "host": "127.0.0.1",
                    "port": 49001,
                    "model_id": "chrome-translator-ru-en",
                    "request_timeout_ms": 20000,
                    "queue_limit": 12,
                    "max_source_chars": 100000
                  },
                  "diagnostics": { "retention_days": 7 }
                }
                """);
                var migrated = BridgeConfig.LoadOrCreate(path);
                Assert(migrated.SchemaVersion == 4, $"v{version} did not migrate to v4");
                Assert(migrated.FailurePolicy == "block", $"v{version} did not migrate fail-closed");
                Assert(migrated.Bridge.QueueLimit == 5, $"v{version} queue was not bounded");
                Assert(migrated.Bridge.MaxSourceChars == 12000, $"v{version} source limit was not bounded");
                Assert(migrated.Handy.Prompt == "${output}", $"v{version} prompt mismatch");
                Assert(Directory.GetFiles(temp, $"config-v{version}.json.schema{version}.*.bak").Length == 1, $"v{version} backup missing");
                Assert(JsonNode.Parse(File.ReadAllText(path))?["schema_version"]?.GetValue<int>() == 4, $"v{version} atomic write missing");
            }

            var badLegacyPath = Path.Combine(temp, "bad-v3.json");
            File.WriteAllText(badLegacyPath, """
            {"schema_version":3,"bridge":{"host":"127.0.0.1","surprise":true}}
            """);
            Throws<BridgeException>(() => BridgeConfig.LoadOrCreate(badLegacyPath));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static Task TestHandyConfigurationPlan()
    {
        var temp = CreateTestDirectory();
        const string secret = "synthetic-secret-token-do-not-log";
        try
        {
            var settingsPath = WriteSyntheticHandySettings(temp, schemaVersion: 2);
            var request = SyntheticHandyRequest(settingsPath, secret);
            var plan = HandyConfigurationTransaction.Analyze(request);

            Assert(plan.CanApply, "patched Handy settings should produce an applicable plan");
            Assert(plan.FailClosedPatchSupported, "patched Handy settings were not recognized");
            Assert(plan.SettingsSchemaVersion == 2, "patched Handy schema mismatch");
            Assert(plan.BlockingErrorCode is null, "applicable Handy plan has a blocking code");
            Assert(plan.Changes.Any(change => change.Path == "post_processing_failure_policy" && change.After == "block"),
                "fail-closed policy change missing");
            Assert(plan.Changes.All(change => change.Path != "bindings.transcribe_with_post_process.current_binding"),
                "translated hotkey changed without an effective-hotkey request");
            Assert(plan.PreservedSettings.Contains("bindings.transcribe", StringComparer.Ordinal),
                "ordinary transcription binding is not declared preserved");

            var diagnostic = request + "\n" + JsonSerializer.Serialize(plan);
            Assert(!diagnostic.Contains(secret, StringComparison.Ordinal), "Handy plan or request diagnostic exposed the bearer token");
            Assert(diagnostic.Contains("[redacted]", StringComparison.Ordinal), "request diagnostic does not disclose redaction");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task TestHandyConfigurationApplyRestore()
    {
        var temp = CreateTestDirectory();
        const string secret = "synthetic-secret-token-do-not-log";
        try
        {
            var settingsPath = WriteSyntheticHandySettings(temp, schemaVersion: 2);
            var originalBytes = File.ReadAllBytes(settingsPath);
            var originalRoot = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
            var request = SyntheticHandyRequest(settingsPath, secret);
            var plan = HandyConfigurationTransaction.Analyze(request);
            var applied = HandyConfigurationTransaction.Apply(request, plan);

            Assert(File.ReadAllBytes(applied.BackupPath).SequenceEqual(originalBytes), "Handy pre-apply backup is not byte exact");
            Assert(applied.OriginalSha256 == plan.OriginalSha256, "Handy original hash changed between plan and apply");
            Assert(applied.AppliedSha256 == plan.CandidateSha256, "Handy applied hash does not match the approved candidate");

            var appliedBytes = File.ReadAllBytes(settingsPath);
            var appliedRoot = JsonNode.Parse(appliedBytes)!.AsObject();
            var before = originalRoot["settings"]!.AsObject();
            var after = appliedRoot["settings"]!.AsObject();

            Assert(after["post_process_enabled"]!.GetValue<bool>(), "Handy post-processing was not enabled");
            Assert(after["experimental_enabled"]!.GetValue<bool>(), "Handy experimental settings were not enabled");
            Assert(after["post_process_provider_id"]!.GetValue<string>() == "custom", "Handy custom provider was not selected");
            Assert(after["post_process_api_keys"]!["custom"]!.GetValue<string>() == secret, "Handy bearer token was not applied");
            Assert(after["post_process_models"]!["custom"]!.GetValue<string>() == BridgeConstants.SelectedModelId,
                "Handy selected model was not applied");
            Assert(after["post_process_selected_prompt_id"]!.GetValue<string>() == "handy_dual_translator_raw_output_v1",
                "Handy prompt was not selected");
            Assert(after["post_processing_failure_policy"]!.GetValue<string>() == "block", "Handy failure policy is not block");

            var prompt = after["post_process_prompts"]!.AsArray()
                .OfType<JsonObject>()
                .Single(item => item["id"]!.GetValue<string>() == "handy_dual_translator_raw_output_v1");
            Assert(prompt["prompt"]!.GetValue<string>() == "${output}", "Handy prompt is not the exact raw-output template");

            foreach (var property in new[]
                     {
                         "selected_model", "selected_microphone", "clamshell_microphone", "selected_output_device",
                         "paste_method", "clipboard_handling", "history_limit", "recording_retention_period", "unrelated"
                     })
            {
                Assert(JsonNode.DeepEquals(before[property], after[property]), $"Handy setting {property} was not preserved");
            }
            Assert(JsonNode.DeepEquals(before["bindings"]!["transcribe"], after["bindings"]!["transcribe"]),
                "ordinary Handy hotkey was not preserved");
            Assert(JsonNode.DeepEquals(before["bindings"]!["transcribe_with_post_process"], after["bindings"]!["transcribe_with_post_process"]),
                "translated Handy hotkey changed without explicit input");
            Assert(JsonNode.DeepEquals(originalRoot["store_sentinel"], appliedRoot["store_sentinel"]),
                "unrelated root data was not preserved");
            Assert(after["post_process_api_keys"]!["openai"]!.GetValue<string>() == "existing-provider-secret",
                "unrelated provider credential was not preserved");

            if (OperatingSystem.IsWindows())
            {
                using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                var currentUser = identity.User ?? throw new Exception("current Windows SID unavailable");
                var backupSecurity = new FileInfo(applied.BackupPath).GetAccessControl();
                var backupOwner = backupSecurity.GetOwner(typeof(SecurityIdentifier));
                Assert(backupOwner is not null && backupOwner.Equals(currentUser), "backup owner is not the current user");
                var rules = backupSecurity.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                    .OfType<FileSystemAccessRule>()
                    .ToArray();
                Assert(rules.Length > 0 && rules.All(rule =>
                        !rule.IsInherited && rule.AccessControlType == AccessControlType.Allow && rule.IdentityReference.Equals(currentUser)),
                    "backup ACL is not restricted to the current user");
            }

            var restored = HandyConfigurationTransaction.Restore(
                settingsPath,
                applied.BackupPath,
                applied.OriginalSha256,
                applied.AppliedSha256);
            Assert(File.ReadAllBytes(settingsPath).SequenceEqual(originalBytes), "Handy restore was not byte exact");
            Assert(File.ReadAllBytes(restored.PreRestoreBackupPath).SequenceEqual(appliedBytes),
                "Handy pre-restore backup does not match the applied settings");
            Assert(restored.RestoredSha256 == applied.OriginalSha256, "Handy restored hash mismatch");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task TestHandyConfigurationStrictness()
    {
        var temp = CreateTestDirectory();
        try
        {
            var unpatchedPath = WriteSyntheticHandySettings(Path.Combine(temp, "unpatched"), schemaVersion: 1);
            var request = SyntheticHandyRequest(unpatchedPath);
            var plan = HandyConfigurationTransaction.Analyze(request);
            Assert(!plan.CanApply && !plan.FailClosedPatchSupported, "unpatched Handy settings were accepted");
            Assert(plan.BlockingErrorCode == "HANDY_PATCH_REQUIRED", "unpatched Handy settings have the wrong blocker");
            Assert(ThrowsBridge(() => HandyConfigurationTransaction.Apply(request, plan)).ErrorCode == "HANDY_PATCH_REQUIRED",
                "unpatched Handy apply did not fail with HANDY_PATCH_REQUIRED");

            var unpatchedV2Path = WriteSyntheticHandySettings(Path.Combine(temp, "unpatched-v2"), schemaVersion: 2);
            var unpatchedV2Root = JsonNode.Parse(File.ReadAllText(unpatchedV2Path))!.AsObject();
            unpatchedV2Root["settings"]!.AsObject().Remove("post_processing_failure_policy");
            File.WriteAllText(unpatchedV2Path, unpatchedV2Root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            var unpatchedV2Request = SyntheticHandyRequest(unpatchedV2Path);
            var unpatchedV2Plan = HandyConfigurationTransaction.Analyze(unpatchedV2Request);
            Assert(!unpatchedV2Plan.CanApply && !unpatchedV2Plan.FailClosedPatchSupported, "unpatched v2 Handy settings were accepted");
            Assert(unpatchedV2Plan.BlockingErrorCode == "HANDY_PATCH_REQUIRED", "unpatched v2 Handy settings have the wrong blocker");

            var duplicatePath = WriteSyntheticHandySettings(Path.Combine(temp, "duplicate"), schemaVersion: 2);
            var duplicateJson = File.ReadAllText(duplicatePath);
            duplicateJson = duplicateJson.Replace(
                "\"selected_model\": \"gigaam-v3\"",
                "\"selected_model\": \"gigaam-v3\", \"selected_model\": \"other\"",
                StringComparison.Ordinal);
            File.WriteAllText(duplicatePath, duplicateJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Assert(ThrowsBridge(() => HandyConfigurationTransaction.Analyze(SyntheticHandyRequest(duplicatePath))).ErrorCode ==
                   "HANDY_CONFIGURATION_INVALID", "duplicate Handy field was not rejected");

            var unsupportedPath = WriteSyntheticHandySettings(Path.Combine(temp, "unsupported"), schemaVersion: 2);
            var unsupportedJson = File.ReadAllText(unsupportedPath).Replace(
                "\"settings_schema_version\": 2",
                "\"settings_schema_version\": 99",
                StringComparison.Ordinal);
            File.WriteAllText(unsupportedPath, unsupportedJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Assert(ThrowsBridge(() => HandyConfigurationTransaction.Analyze(SyntheticHandyRequest(unsupportedPath))).ErrorCode ==
                   "HANDY_VERSION_UNSUPPORTED", "unsupported Handy schema was not rejected");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task TestHandyConfigurationToctou()
    {
        var temp = CreateTestDirectory();
        try
        {
            var settingsPath = WriteSyntheticHandySettings(temp, schemaVersion: 2);
            var request = SyntheticHandyRequest(settingsPath);
            var plan = HandyConfigurationTransaction.Analyze(request);
            File.AppendAllText(settingsPath, " ", Encoding.UTF8);

            var error = ThrowsBridge(() => HandyConfigurationTransaction.Apply(request, plan));
            Assert(error.ErrorCode == "HANDY_CONFIG_CHANGED", "Handy TOCTOU change produced the wrong error");
            Assert(Directory.GetFiles(temp, "settings_store.json.*.bak").Length == 0,
                "Handy TOCTOU refusal created an unnecessary backup");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task TestProductReadiness()
    {
        var temp = CreateTestDirectory();
        try
        {
            var path = Path.Combine(temp, "product-readiness.json");
            var tracker = new ProductReadinessTracker(path);
            Assert(!tracker.Snapshot.RequiredUserFlowGatesPass, "new readiness state must be unproven");
            tracker.RecordHandyAnalysis(detected: true, observedSettingsSha256: new string('A', 64));
            Assert(tracker.LoadErrorCode is null && tracker.Snapshot.HandySettingsSha256 == new string('a', 64),
                "uppercase transaction hash was not normalized before readiness validation");
            tracker.RecordHandyConfiguration(new string('a', 64), translatedHotkeyConfigured: true);
            Assert(tracker.Snapshot.HandyConfigured == "not_evaluated", "configuration alone promoted the Handy gate");
            Assert(tracker.Snapshot.TranslatedHotkeyGate == "not_evaluated", "configured hotkey was incorrectly treated as tested");
            Assert(tracker.Snapshot.FailClosedProven == "not_evaluated", "configuration incorrectly proved fail-closed");

            var reloaded = new ProductReadinessTracker(path);
            Assert(reloaded.LoadErrorCode is null && reloaded.Snapshot.HandySettingsSha256 == new string('a', 64),
                "readiness state did not survive reload");

            var sessionId = Guid.NewGuid();
            var ledgerId = $"owner-{sessionId:N}";
            var report = new ProductReadinessAcceptanceReport
            {
                SchemaVersion = "3.0",
                SessionId = sessionId,
                LedgerId = ledgerId,
                CandidateVersion = BridgeConstants.ProductVersion,
                CandidateFreezeSha256 = new string('f', 64),
                OperatorId = "owner-local-operator",
                ReportStatus = "pass",
                RunRecordCount = 40,
                CriticalFailureCount = 0,
                RunRecordsSha256 = new string('b', 64),
                HandySettingsSha256 = new string('a', 64),
                CompletedAtUtc = DateTimeOffset.UtcNow,
                P0Total = 40,
                P0Pass = 40,
                P0Fail = 0,
                P0NotEvaluated = 0,
                P0NotApplicable = 0,
                P0Gates = CreatePassP0Gates(),
                DerivedReadiness = new ProductReadinessGateSet
                {
                    HandyDetected = "pass",
                    HandyConfigured = "pass",
                    TranslatedHotkeyConfigured = "pass",
                    TranslatedHotkeyTested = "pass",
                    FailClosedProven = "pass",
                    LastEndToEndSmoke = "pass"
                }
            };
            var reportPath = Path.Combine(temp, "acceptance-report.json");
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report));
            var reportHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(reportPath))).ToLowerInvariant();
            var ledger = new ProductReadinessLedgerEntry
            {
                SchemaVersion = "2.0",
                LedgerId = ledgerId,
                SessionId = sessionId,
                AcceptanceReportSha256 = reportHash,
                PreviousEntrySha256 = null,
                RecordedAtUtc = DateTimeOffset.UtcNow
            };
            var ledgerPath = Path.Combine(temp, "ledger-entry.json");
            File.WriteAllText(ledgerPath, JsonSerializer.Serialize(ledger));
            reloaded.RecordValidatedAcceptanceReport(reportPath, ledgerPath);
            Assert(reloaded.Snapshot.RequiredUserFlowGatesPass && reloaded.Snapshot.HasValidatedAcceptanceAuthority,
                "report/ledger-bound user-flow gates did not produce ready state");

            File.AppendAllText(reportPath, " ");
            var mismatch = ThrowsBridge(() => reloaded.RecordValidatedAcceptanceReport(reportPath, ledgerPath));
            Assert(mismatch.ErrorCode == "CONFIGURATION_INVALID", "tampered acceptance report remained authoritative");
            reloaded.RecordRestore();
            Assert(!reloaded.Snapshot.RequiredUserFlowGatesPass && reloaded.Snapshot.HandyConfigured == "not_evaluated",
                "restore did not invalidate user-flow evidence");

            File.WriteAllText(path, "{\"schema_version\":2,\"schema_version\":2}");
            var rejected = new ProductReadinessTracker(path);
            Assert(rejected.LoadErrorCode == "CONFIGURATION_INVALID", "duplicate readiness field was not rejected");
            Assert(!rejected.Snapshot.RequiredUserFlowGatesPass, "invalid readiness file failed open");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task TestAcceptanceFingerprint()
    {
        var keyBytes = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        var key = Convert.ToBase64String(keyBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var composed = AcceptanceFingerprint.Compute(key, "  Caf\u00e9\r\nline  ");
        var decomposed = AcceptanceFingerprint.Compute(key, "  Cafe\u0301\nline  ");
        Assert(composed == decomposed && AcceptanceFingerprint.IsFingerprint(composed),
            "NFC/line-ending normalization did not produce one session HMAC");
        Assert(AcceptanceFingerprint.Compute(key, "Caf\u00e9\nline") != composed,
            "HMAC v2 hid leading/trailing boundary whitespace");
        Assert(AcceptanceFingerprint.Normalize(" \nA\u200dB\u200c\n ") == " \nA\u200dB\u200c\n ",
            "HMAC v2 normalization changed boundary whitespace or joiners");

        var otherKeyBytes = keyBytes.ToArray();
        otherKeyBytes[0] ^= 0xff;
        var otherKey = Convert.ToBase64String(otherKeyBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert(AcceptanceFingerprint.Compute(otherKey, "Caf\u00e9\nline") != composed,
            "acceptance fingerprint was not bound to the ephemeral session key");
        return Task.CompletedTask;
    }

    private static Task TestObjectiveReadbackExactDelta()
    {
        const string key = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8";
        const string expected = "6994b7f01140eb8d99bd8dc6b8864797e27d3d848ba0746acfa389f61bd2814b";
        var result = AcceptanceTargetReadback.Analyze(
            key,
            "sentinel",
            "sentinel translated\r\nline ",
            expected,
            17,
            lateDeltaObserved: false);
        Assert(result.ObjectiveReadback && result.DeltaHmac == expected &&
               result.DeltaChars == 17 && result.LogicalInsertionCount == 1,
            "objective target readback trimmed, mis-normalized or miscounted the exact appended delta");
        return Task.CompletedTask;
    }

    private static Task TestObjectiveReadbackCounts()
    {
        const string key = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8";
        const string okHmac = "13ee23720bc78fddc4521bd0b80700bf79deea59788cb0486fd9ec02277db0e8";
        var unchanged = AcceptanceTargetReadback.Analyze(key, "sentinel", "sentinel", null, null, false);
        var duplicate = AcceptanceTargetReadback.Analyze(key, "sentinel", "sentinelokok", okHmac, 2, false);
        var replaced = AcceptanceTargetReadback.Analyze(key, "sentinel", "unrelated", okHmac, 2, false);
        Assert(unchanged.ObjectiveReadback && unchanged.DeltaHmac is null &&
               unchanged.LogicalInsertionCount == 0,
            "objective target readback did not prove an unchanged target");
        Assert(duplicate.ObjectiveReadback && duplicate.LogicalInsertionCount == 2,
            "objective target readback did not detect duplicate identical insertion");
        Assert(!replaced.ObjectiveReadback && replaced.LogicalInsertionCount == 0,
            "objective target readback accepted a replaced/unbound field as an appended delta");
        return Task.CompletedTask;
    }

    private static Task TestExternalTargetPolicy()
    {
        Assert(AcceptanceExternalTarget.ObserverKind("notepad") == "uia_text" &&
               AcceptanceExternalTarget.ObserverKind("edge_textarea") == "local_dom_harness" &&
               AcceptanceExternalTarget.ObserverKind("vscode_editor") == "uia_text",
            "external target observer policy is not exact");
        Assert(AcceptanceExternalTarget.IsAllowedProcess("notepad", "Notepad.exe") &&
               AcceptanceExternalTarget.IsAllowedProcess("edge_textarea", "msedge") &&
               AcceptanceExternalTarget.IsAllowedProcess("codex_composer", "Codex") &&
               AcceptanceExternalTarget.IsAllowedProcess("codex_composer", "ChatGPT.exe") &&
               AcceptanceExternalTarget.IsAllowedProcess("vscode_editor", "Code.exe") &&
               !AcceptanceExternalTarget.IsAllowedProcess("notepad", "msedge") &&
               !AcceptanceExternalTarget.IsAllowedProcess("codex_composer", "chrome"),
            "external target process policy accepted a mismatched target");
        return Task.CompletedTask;
    }

    private static async Task TestLocalTextareaHarness()
    {
        await using var harness = await AcceptanceLocalTextareaHarness.StartAsync(CancellationToken.None);
        Assert(harness.PageUri.Host == "127.0.0.1" && harness.PageUri.Scheme == Uri.UriSchemeHttp,
            "local textarea harness is not bound to literal IPv4 loopback");
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        using var page = await client.GetAsync(harness.PageUri);
        var html = await page.Content.ReadAsStringAsync();
        Assert(page.IsSuccessStatusCode &&
               page.Headers.CacheControl is { NoStore: true } &&
               page.Headers.TryGetValues("Content-Security-Policy", out var policies) &&
               policies.Single().Contains("connect-src 'self'", StringComparison.Ordinal) &&
               html.Contains("id=\"hdt-target\"", StringComparison.Ordinal),
            "local textarea page is not a bounded no-store self-only harness");

        const string exact = " \nA\u200dB\u200c\n ";
        using var post = await client.PostAsync(
            new Uri(harness.PageUri, "value"),
            new StringContent(exact, Encoding.UTF8, "text/plain"));
        Assert(post.IsSuccessStatusCode && harness.ReadValue() == exact,
            "local textarea harness changed or failed to capture exact DOM content");
    }

    private static Task TestFailureUiWitnessPolicy()
    {
        Assert(AcceptanceUiWitnessPolicy.IsAuthoritative(
                   "handy.exe", "Handy - translation blocked - recovery available",
                   "button", visible: true, enabled: true) &&
               !AcceptanceUiWitnessPolicy.IsAuthoritative(
                   "HandyLocalChromeTranslatorBridge", "Handy - translation blocked - recovery available",
                   "button", visible: true, enabled: true) &&
               !AcceptanceUiWitnessPolicy.IsAuthoritative(
                   "handy", "Handy recording status", "button", visible: true, enabled: true) &&
               !AcceptanceUiWitnessPolicy.IsAuthoritative(
                   "handy", "Handy - translation blocked - recovery available",
                   "button", visible: true, enabled: false),
            "failure UI witness policy accepted emitted-only, wrong-process or disabled evidence");
        return Task.CompletedTask;
    }

    private static Task TestOwnerP0GateEvaluatorAdversarial()
    {
        var temp = CreateTestDirectory();
        try
        {
            var schemas = Path.Combine(temp, "schemas");
            var release = Path.Combine(temp, "release");
            Directory.CreateDirectory(schemas);
            Directory.CreateDirectory(release);
            var indexSchemaName = "owner-p0-evidence-index.schema.v3.json";
            var freezeSchemaName = "candidate-freeze.schema.v3.json";
            File.Copy(FindRepositoryFile(Path.Combine("schemas", indexSchemaName)), Path.Combine(schemas, indexSchemaName));
            File.Copy(FindRepositoryFile(Path.Combine("schemas", freezeSchemaName)), Path.Combine(schemas, freezeSchemaName));
            string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            var indexSchemaHash = Hash(Path.Combine(schemas, indexSchemaName));
            var freezeSchemaHash = Hash(Path.Combine(schemas, freezeSchemaName));
            var evaluatorSha = new string('a', 64);
            var schemaHashes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["acceptance-protocol.schema.v2.json"] = new string('1', 64),
                ["handy-acceptance-event.schema.v2.json"] = new string('2', 64),
                ["acceptance-run-record.schema.json"] = new string('3', 64),
                ["product-readiness-acceptance.schema.v3.json"] = new string('4', 64),
                ["acceptance-authority-ledger.schema.v2.json"] = new string('5', 64),
                [freezeSchemaName] = freezeSchemaHash,
                ["candidate-package-manifest.schema.v1.json"] = new string('6', 64),
                [indexSchemaName] = indexSchemaHash,
                ["owner-p0-derived-gates.schema.v3.json"] = new string('7', 64),
                ["final-owner-release-manifest.schema.v3.json"] = new string('8', 64),
                ["static-validation.schema.v3.json"] = new string('a', 64),
                ["web-validation.schema.v3.json"] = new string('b', 64),
                ["local-validation.schema.v3.json"] = new string('c', 64),
                ["deterministic-content.schema.v3.json"] = new string('d', 64),
                ["rollback-restore.schema.v3.json"] = new string('e', 64),
                ["owner-approval.schema.v3.json"] = new string('f', 64),
                ["config.schema.v4.json"] = new string('9', 64)
            };
            var freeze = new CandidateFreezeDocument
            {
                SchemaVersion = "3.0",
                Candidate = CreateAcceptanceRunRecord().Candidate with { GateEvaluatorSha256 = evaluatorSha },
                GitTag = $"v{BridgeConstants.ProductVersion}",
                BaselineGitCommit = "b71aa21ed170459e678d08eb4755a74d8e223074",
                BaselineGitTree = "c8cfb532dade3a6b21fdc5b29b5a18c87c72fda9",
                BranchName = "codex/test-release-authority",
                BaselineIsAncestor = true,
                GitStatusClean = true,
                CreatedAtUtc = DateTimeOffset.Parse("2026-08-11T00:00:00Z"),
                OriginalHandySha256 = new string('b', 64),
                HandyPatchSha256 = new string('c', 64),
                CandidatePackageManifestSha256 = new string('d', 64),
                HandySourceCommit = "17d6c763413e3e29ec5cee76aa19ad01eccb73b2",
                HandySourceTree = "741615b433d5722e19a52180a1dd11b4150f4c90",
                OriginalSettingsSha256 = new string('e', 64),
                OrdinaryBinding = "ctrl+space",
                ExtensionId = BridgeConstants.ExtensionId,
                ExtensionVersion = "0.5.0.2",
                SchemaSha256 = schemaHashes
            };
            var freezePath = Path.Combine(release, "CANDIDATE_FREEZE.json");
            File.WriteAllText(freezePath, JsonSerializer.Serialize(freeze));
            var freezeHash = Hash(freezePath);
            var freezeArtifact = new OwnerP0EvidenceIndexArtifact(
                OwnerEvidenceRoles.CandidateFreeze,
                "release/CANDIDATE_FREEZE.json",
                freezeHash,
                "urn:handy:candidate-freeze:3.0",
                $"schemas/{freezeSchemaName}",
                freezeSchemaHash);
            var index = new OwnerP0EvidenceIndex(
                "3.0",
                "urn:handy:owner-p0-evidence-index:3.0",
                $"schemas/{indexSchemaName}",
                indexSchemaHash,
                BridgeConstants.ProductVersion,
                freezeHash,
                [freezeArtifact]);
            var indexPath = Path.Combine(release, "owner-p0-evidence-index.json");
            File.WriteAllText(indexPath, JsonSerializer.Serialize(index));

            var first = OwnerP0GateEvaluator.Evaluate(temp, indexPath, evaluatorSha);
            var second = OwnerP0GateEvaluator.Evaluate(temp, indexPath, evaluatorSha);
            Assert(first.Gates.Count == 40 && first.P0Pass == 1 && first.P0NotEvaluated == 39 &&
                   OwnerP0GateEvaluator.Serialize(first).SequenceEqual(OwnerP0GateEvaluator.Serialize(second)),
                "gate evaluator is not complete and reproducible with partial typed evidence");

            var fakeHashIndex = index with
            {
                Artifacts = [freezeArtifact with { Sha256 = new string('f', 64) }]
            };
            var fakeHashPath = Path.Combine(release, "fake-hash-index.json");
            File.WriteAllText(fakeHashPath, JsonSerializer.Serialize(fakeHashIndex));
            Throws<InvalidDataException>(() => OwnerP0GateEvaluator.Evaluate(temp, fakeHashPath, evaluatorSha));

            var staleIndexPath = Path.Combine(release, "stale-index.json");
            File.WriteAllText(staleIndexPath, JsonSerializer.Serialize(index with { CandidateVersion = "0.5.0-rc.3" }));
            Throws<InvalidDataException>(() => OwnerP0GateEvaluator.Evaluate(temp, staleIndexPath, evaluatorSha));

            var manual = JsonNode.Parse(JsonSerializer.Serialize(index))!.AsObject();
            manual["status"] = "pass";
            var manualPath = Path.Combine(release, "manual-status-index.json");
            File.WriteAllText(manualPath, manual.ToJsonString());
            Throws<JsonException>(() => OwnerP0GateEvaluator.Evaluate(temp, manualPath, evaluatorSha));

            var wrongRolePath = Path.Combine(release, "wrong-role-schema-index.json");
            File.WriteAllText(wrongRolePath, JsonSerializer.Serialize(index with
            {
                Artifacts =
                [
                    freezeArtifact,
                    freezeArtifact with { Role = OwnerEvidenceRoles.StaticValidation }
                ]
            }));
            Throws<InvalidDataException>(() => OwnerP0GateEvaluator.Evaluate(temp, wrongRolePath, evaluatorSha));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static async Task TestAcceptanceRuntime()
    {
        var runtime = new AcceptanceRuntime();
        var session = runtime.BeginSession(TimeSpan.FromMinutes(5));
        Assert(runtime.IsActive, "acceptance session did not become active");
        Assert(session.Token.Length >= 43, "acceptance token is too short");

        var rejected = ThrowsBridge(() => runtime.BeginCase(
            session.SessionId,
            "wrong-token",
            "fault.web-disabled",
            BridgeConstants.GoogleTranslateWebProviderId,
            AcceptanceFaultIds.WebDisabled));
        Assert(rejected.ErrorCode == "BRIDGE_AUTH_FAILED", "acceptance case accepted a wrong token");

        runtime.BeginCase(
            session.SessionId,
            session.Token,
            "fault.web-disabled",
            BridgeConstants.GoogleTranslateWebProviderId,
            AcceptanceFaultIds.WebDisabled);
        var now = DateTimeOffset.UtcNow;
        runtime.ObserveRequest(new AcceptanceRequestMetadata(
            Guid.NewGuid().ToString("D"),
            BridgeConstants.SelectedModelId,
            BridgeConstants.GoogleTranslateWebProviderId,
            new string('a', 64),
            17,
            now,
            now.AddSeconds(10)));
        var fault = await runtime.TryInjectFaultAsync(
            new AcceptanceFaultRequest(
                Guid.NewGuid().ToString("D"),
                BridgeConstants.SelectedModelId,
                BridgeConstants.GoogleTranslateWebProviderId,
                now.AddSeconds(10)),
            CancellationToken.None);
        Assert(fault is { Success: false, ErrorCode: "WEB_PROVIDER_DISABLED" }, "acceptance fault was not injected");
        runtime.ObserveTerminal(new AcceptanceTerminalMetadata(
            Guid.NewGuid().ToString("D"),
            BridgeConstants.SelectedModelId,
            BridgeConstants.GoogleTranslateWebProviderId,
            false,
            "WEB_PROVIDER_DISABLED",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            1,
            DateTimeOffset.UtcNow));

        var completed = runtime.CompleteCase(session.SessionId, session.Token);
        Assert(completed.Requests.Count == 1 && completed.Terminals.Count == 1,
            "acceptance metadata correlation was incomplete");
        Assert(completed.FaultExpiredAfterCase, "acceptance fault did not expire with its case");
        var afterCase = await runtime.TryInjectFaultAsync(
            new AcceptanceFaultRequest(
                Guid.NewGuid().ToString("D"),
                BridgeConstants.SelectedModelId,
                BridgeConstants.GoogleTranslateWebProviderId,
                DateTimeOffset.UtcNow.AddSeconds(10)),
            CancellationToken.None);
        Assert(afterCase is null, "acceptance fault leaked beyond its case");
        runtime.EndSession(session.SessionId, session.Token);
        Assert(!runtime.IsActive, "acceptance session did not expire explicitly");
    }

    private static Task TestHandyAcceptanceTelemetryIntegrity()
    {
        var runtime = new AcceptanceRuntime();
        var session = runtime.BeginSession(TimeSpan.FromMinutes(5));
        runtime.SetHandyChannelAuthenticated(session.SessionId, session.Token);
        const string caseId = "web.physical.integrity";
        runtime.BeginCase(
            session.SessionId,
            session.Token,
            caseId,
            BridgeConstants.GoogleTranslateWebProviderId);
        var recordingId = Guid.NewGuid();
        var duplicateId = Guid.NewGuid();
        var hotkey = new HandyAcceptanceEvent
        {
            SessionId = session.SessionId,
            CaseId = caseId,
            EventId = duplicateId,
            RecordingSessionId = null,
            Type = HandyAcceptanceEventTypes.GlobalShortcutCallback,
            MonotonicMilliseconds = 1,
            Payload = new JsonObject
            {
                ["binding_canonical"] = "alt+space",
                ["callback_sequence"] = 1,
                ["callbacks_in_window"] = 1
            }
        };
        runtime.ObserveHandyEvent(session.SessionId, session.Token, hotkey);
        var duplicate = new HandyAcceptanceEvent
        {
            SessionId = session.SessionId,
            CaseId = caseId,
            EventId = duplicateId,
            RecordingSessionId = recordingId,
            Type = HandyAcceptanceEventTypes.RecordingStarted,
            MonotonicMilliseconds = 2,
            Payload = new JsonObject
            {
                ["trigger_origin"] = "global_shortcut",
                ["binding_canonical"] = "alt+space",
                ["mode"] = "transcribe_with_post_process",
                ["selected_device_hmac"] = new string('a', 64),
                ["sample_rate"] = 48_000,
                ["channels"] = 1,
                ["recording_sequence"] = 1,
                ["callback_sequence"] = 1
            }
        };
        Throws<InvalidDataException>(() =>
            runtime.ObserveHandyEvent(session.SessionId, session.Token, duplicate));
        _ = runtime.CompleteCase(session.SessionId, session.Token);
        Throws<InvalidDataException>(() =>
            runtime.ObserveHandyEvent(session.SessionId, session.Token, duplicate with { EventId = Guid.NewGuid() }));
        runtime.RecordRejectedHandyEvent(session.SessionId, session.Token, "late_event");
        var integrityFailure = ThrowsBridge(() => runtime.BeginCase(
            session.SessionId,
            session.Token,
            "web.physical.after-late",
            BridgeConstants.GoogleTranslateWebProviderId));
        Assert(integrityFailure.ErrorCode == "CONFIGURATION_INVALID",
            "a rejected late Handy event did not poison the acceptance session");

        var serialized = JsonSerializer.Serialize(hotkey);
        var withPlaintext = serialized.Replace(
            "\"callbacks_in_window\":1",
            "\"callbacks_in_window\":1,\"source_text\":\"forbidden\"",
            StringComparison.Ordinal);
        Throws<InvalidDataException>(() => HandyAcceptanceEvent.Parse(withPlaintext));

        var validRecord = CreateAcceptanceRunRecord();
        var zeroSamples = validRecord with
        {
            Handy = validRecord.Handy with
            {
                Telemetry = validRecord.Handy.Telemetry with
                {
                    CapturedSamples = 0,
                    AudioDurationMilliseconds = 0,
                    ZeroSample = true
                }
            }
        };
        Throws<InvalidDataException>(zeroSamples.Validate);
        var cliTrigger = validRecord with
        {
            Handy = validRecord.Handy with
            {
                Telemetry = validRecord.Handy.Telemetry with { TriggerOrigin = "cli" }
            },
            Hotkey = validRecord.Hotkey with { PhysicalKeypress = false, TriggerOrigin = "cli" }
        };
        Throws<InvalidDataException>(cliTrigger.Validate);
        var probeOnlyExternal = validRecord with
        {
            CaseId = "external.notepad",
            Environment = validRecord.Environment with { TargetApplication = "notepad" }
        };
        Throws<InvalidDataException>(probeOnlyExternal.Validate);
        var authoritativeFailure = CreateCompleteAcceptanceRecords(Guid.NewGuid())[^1];
        var emittedOnlyFailure = authoritativeFailure with
        {
            UiWitness = authoritativeFailure.UiWitness with
            {
                NotificationUiObserved = false,
                RecoveryControlObserved = false,
                ProcessIdentityHmac = null,
                ControlIdentityHmac = null,
                Visible = false,
                Enabled = false,
                ObservedMonotonicMilliseconds = null,
                OwnerActionMonotonicMilliseconds = null
            }
        };
        Throws<InvalidDataException>(emittedOnlyFailure.Validate);
        var timeReversedUiWitness = authoritativeFailure with
        {
            UiWitness = authoritativeFailure.UiWitness with
            {
                ObservedMonotonicMilliseconds = 120,
                OwnerActionMonotonicMilliseconds = 110
            }
        };
        Throws<InvalidDataException>(timeReversedUiWitness.Validate);
        runtime.EndSession(session.SessionId, session.Token);
        return Task.CompletedTask;
    }

    private static Task TestAcceptanceProtocolStrictness()
    {
        var sessionId = Guid.NewGuid();
        var duplicate =
            $"{{\"protocol_version\":\"1.0\",\"message_id\":\"{Guid.NewGuid():D}\",\"session_id\":\"{sessionId:D}\"," +
            "\"case_id\":null,\"type\":\"session_finalize\",\"type\":\"session_finalize\"," +
            "\"sent_at\":\"2026-08-10T12:00:00Z\",\"payload\":{}}";
        Throws<InvalidDataException>(() => AcceptanceProtocol.Parse(duplicate));
        Throws<InvalidDataException>(() => AcceptanceProtocol.Serialize(new AcceptanceProtocolEnvelope
        {
            SessionId = sessionId,
            CaseId = "web.physical.invalid-window",
            Type = "case_begin",
            Payload = new JsonObject
            {
                ["mode"] = "translated_failure",
                ["observation_window_ms"] = 5_000,
                ["prompt_id"] = "fault.1",
                ["target_mode"] = "multiline"
            }
        }));
        Throws<InvalidDataException>(() => AcceptanceProtocol.Serialize(new AcceptanceProtocolEnvelope
        {
            SessionId = sessionId,
            CaseId = "fault.external.invalid",
            Type = "case_begin",
            Payload = new JsonObject
            {
                ["mode"] = "translated_failure",
                ["observation_window_ms"] = 20_000,
                ["prompt_id"] = "fault.1",
                ["target_mode"] = "multiline",
                ["target_application"] = "notepad",
                ["content_lane"] = "physical_marker",
                ["expected_marker"] = "синий маяк отказ"
            }
        }));
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var proof = AcceptanceProtocol.ComputeAuthProof(token, sessionId, "probe");
        Assert(AcceptanceProtocol.VerifyAuthProof(token, sessionId, "probe", proof) &&
               !AcceptanceProtocol.VerifyAuthProof(token + "x", sessionId, "probe", proof),
            "acceptance pipe authentication proof was not token-bound");
        return Task.CompletedTask;
    }

    private static async Task TestAcceptancePipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var sessionId = Guid.NewGuid();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var server = new AcceptancePipeServer(sessionId, token);
        await using var client = new AcceptancePipeClient(sessionId, server.PipeName, token);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var serverConnection = server.WaitForConnectionAsync(timeout.Token);
        await client.ConnectAsync(timeout.Token);
        await serverConnection;

        var clientHello = await server.Messages.ReadAsync(timeout.Token);
        var serverHello = await client.Messages.ReadAsync(timeout.Token);
        Assert(clientHello.Type == "session_hello" && clientHello.Payload["role"]?.GetValue<string>() == "probe",
            "acceptance server did not receive the authenticated probe hello");
        Assert(serverHello.Type == "session_hello" && serverHello.Payload["role"]?.GetValue<string>() == "wizard",
            "acceptance client did not receive the wizard hello");

        await client.SendAsync(
            "probe_ready",
            null,
            new JsonObject { ["process_hash"] = new string('a', 64) },
            timeout.Token);
        var ready = await server.Messages.ReadAsync(timeout.Token);
        Assert(ready.Type == "probe_ready", "acceptance pipe did not relay metadata");

        Throws<InvalidDataException>(() => AcceptanceProtocol.Serialize(new AcceptanceProtocolEnvelope
        {
            SessionId = sessionId,
            Type = "probe_ready",
            Payload = new JsonObject
            {
                ["process_hash"] = new string('a', 64),
                ["source_text"] = "forbidden"
            }
        }));
        Throws<InvalidDataException>(() => new AcceptancePipeClient(Guid.NewGuid(), server.PipeName, token));
    }

    private static Task TestAcceptanceRunSchema()
    {
        var schemaPath = FindRepositoryFile(Path.Combine("schemas", "acceptance-run-record.schema.json"));
        var schema = JsonNode.Parse(File.ReadAllText(schemaPath))?.AsObject()
                     ?? throw new Exception("acceptance run schema is not an object");
        var runtime = JsonSerializer.SerializeToNode(CreateAcceptanceRunRecord())?.AsObject()
                      ?? throw new Exception("acceptance run record did not serialize as an object");
        AssertSchemaObjectMatchesRuntime(schema, runtime, "acceptance-run-record");
        return Task.CompletedTask;
    }

    private static Task TestAcceptanceAuthoritySchemas()
    {
        var schemasDirectory = Path.GetDirectoryName(FindRepositoryFile(
            Path.Combine("schemas", "acceptance-run-record.schema.json")))!;
        foreach (var path in Directory.GetFiles(schemasDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            using var parsed = JsonDocument.Parse(File.ReadAllText(path));
            AssertNoDuplicateFields(parsed.RootElement, Path.GetFileName(path));
        }

        var sessionId = Guid.NewGuid();
        var report = new ProductReadinessAcceptanceReport
        {
            SchemaVersion = "3.0",
            SessionId = sessionId,
            LedgerId = $"owner-{sessionId:N}",
            CandidateVersion = BridgeConstants.ProductVersion,
            CandidateFreezeSha256 = new string('f', 64),
            OperatorId = "owner-local-operator",
            ReportStatus = "pass",
            RunRecordCount = 40,
            CriticalFailureCount = 0,
            RunRecordsSha256 = new string('a', 64),
            HandySettingsSha256 = new string('b', 64),
            CompletedAtUtc = DateTimeOffset.UtcNow,
            P0Total = 40,
            P0Pass = 40,
            P0Fail = 0,
            P0NotEvaluated = 0,
            P0NotApplicable = 0,
            P0Gates = CreatePassP0Gates(),
            DerivedReadiness = new ProductReadinessGateSet
            {
                HandyDetected = "pass",
                HandyConfigured = "pass",
                TranslatedHotkeyConfigured = "pass",
                TranslatedHotkeyTested = "pass",
                FailClosedProven = "pass",
                LastEndToEndSmoke = "pass"
            }
        };
        var reportSchema = JsonNode.Parse(File.ReadAllText(Path.Combine(
            schemasDirectory, "product-readiness-acceptance.schema.v3.json")))!.AsObject();
        var reportRuntime = JsonSerializer.SerializeToNode(report)!.AsObject();
        AssertSchemaObjectMatchesRuntime(reportSchema, reportRuntime, "product-readiness-acceptance");

        var ledger = new ProductReadinessLedgerEntry
        {
            SchemaVersion = "2.0",
            LedgerId = report.LedgerId,
            SessionId = sessionId,
            AcceptanceReportSha256 = new string('c', 64),
            PreviousEntrySha256 = null,
            RecordedAtUtc = DateTimeOffset.UtcNow
        };
        var ledgerSchema = JsonNode.Parse(File.ReadAllText(Path.Combine(
            schemasDirectory, "acceptance-authority-ledger.schema.v2.json")))!.AsObject();
        var ledgerRuntime = JsonSerializer.SerializeToNode(ledger)!.AsObject();
        AssertSchemaObjectMatchesRuntime(ledgerSchema, ledgerRuntime, "acceptance-authority-ledger");

        var coreSchemaHashes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["acceptance-protocol.schema.v2.json"] = new string('a', 64),
            ["handy-acceptance-event.schema.v2.json"] = new string('b', 64),
            ["acceptance-run-record.schema.json"] = new string('c', 64),
            ["product-readiness-acceptance.schema.v3.json"] = new string('d', 64),
            ["acceptance-authority-ledger.schema.v2.json"] = new string('e', 64),
            ["candidate-freeze.schema.v3.json"] = new string('f', 64),
            ["candidate-package-manifest.schema.v1.json"] = new string('0', 64),
            ["owner-p0-evidence-index.schema.v3.json"] = new string('1', 64),
            ["owner-p0-derived-gates.schema.v3.json"] = new string('2', 64),
            ["final-owner-release-manifest.schema.v3.json"] = new string('4', 64),
            ["static-validation.schema.v3.json"] = new string('5', 64),
            ["web-validation.schema.v3.json"] = new string('6', 64),
            ["local-validation.schema.v3.json"] = new string('7', 64),
            ["deterministic-content.schema.v3.json"] = new string('8', 64),
            ["rollback-restore.schema.v3.json"] = new string('9', 64),
            ["owner-approval.schema.v3.json"] = new string('a', 64),
            ["config.schema.v4.json"] = new string('3', 64)
        };
        var freeze = new CandidateFreezeDocument
        {
            SchemaVersion = "3.0",
            Candidate = CreateAcceptanceRunRecord().Candidate,
            GitTag = $"v{BridgeConstants.ProductVersion}",
            BaselineGitCommit = "b71aa21ed170459e678d08eb4755a74d8e223074",
            BaselineGitTree = "c8cfb532dade3a6b21fdc5b29b5a18c87c72fda9",
            BranchName = "codex/0.5.0-final-release-authority",
            BaselineIsAncestor = true,
            GitStatusClean = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            OriginalHandySha256 = new string('a', 64),
            HandyPatchSha256 = new string('b', 64),
            CandidatePackageManifestSha256 = new string('d', 64),
            HandySourceCommit = "17d6c763413e3e29ec5cee76aa19ad01eccb73b2",
            HandySourceTree = "741615b433d5722e19a52180a1dd11b4150f4c90",
            OriginalSettingsSha256 = new string('c', 64),
            OrdinaryBinding = "ctrl+space",
            ExtensionId = BridgeConstants.ExtensionId,
            ExtensionVersion = "0.5.0.2",
            SchemaSha256 = coreSchemaHashes
        };
        var freezeSchema = JsonNode.Parse(File.ReadAllText(Path.Combine(
            schemasDirectory, "candidate-freeze.schema.v3.json")))!.AsObject();
        var freezeRuntime = JsonSerializer.SerializeToNode(freeze)!.AsObject();
        var freezeProperties = freezeSchema["properties"]!.AsObject();
        Assert(freezeSchema["additionalProperties"]?.GetValue<bool>() == false &&
               freezeProperties.Select(pair => pair.Key).Order(StringComparer.Ordinal).SequenceEqual(
                   freezeRuntime.Select(pair => pair.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal),
            "candidate-freeze top-level schema differs from runtime");
        AssertSchemaObjectMatchesRuntime(
            freezeProperties["candidate"]!.AsObject(),
            freezeRuntime["candidate"]!.AsObject(),
            "candidate-freeze.candidate");
        var schemaHashSchema = freezeProperties["schema_sha256"]!.AsObject();
        Assert(schemaHashSchema["additionalProperties"]?["$ref"]?.GetValue<string>() == "#/$defs/sha256" &&
               schemaHashSchema["required"]!.AsArray().Select(node => node!.GetValue<string>()).All(coreSchemaHashes.ContainsKey),
            "candidate-freeze schema hash inventory is not strict and extensible");
        var finalManifestSchema = JsonNode.Parse(File.ReadAllText(Path.Combine(
            schemasDirectory, "final-owner-release-manifest.schema.v3.json")))!.AsObject();
        var finalRequired = finalManifestSchema["required"]!.AsArray()
            .Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        Assert(finalRequired.IsSupersetOf(new[]
               {
                   "owner_local_status", "distribution_status", "signing_status",
                   "patched_handy_trust_acceptance", "owner_approval"
               }),
            "final manifest omits a required owner-local/distribution trust axis");
        return Task.CompletedTask;
    }

    private static Task TestAcceptanceEvidenceWriter()
    {
        var temp = CreateTestDirectory();
        try
        {
            var writer = new AcceptanceEvidenceWriter(temp);
            var record = CreateAcceptanceRunRecord();
            var written = writer.Write(record);
            Assert(written.Evidence.RecordSha256 is { Length: 64 }, "acceptance record hash is missing");
            var recordPath = Path.Combine(temp, "runs", $"{record.RunId:D}.json");
            Assert(File.Exists(recordPath) && File.Exists(writer.JsonlPath), "acceptance evidence files were not created");
            var serialized = File.ReadAllText(recordPath);
            Assert(!serialized.Contains("\"source_text\"", StringComparison.OrdinalIgnoreCase) &&
                   !serialized.Contains("\"translated_text\"", StringComparison.OrdinalIgnoreCase) &&
                   !serialized.Contains("\"window_title\"", StringComparison.OrdinalIgnoreCase),
                "acceptance evidence persisted a forbidden plaintext field");
            Assert(File.ReadLines(writer.JsonlPath).Count() == 1, "acceptance JSONL did not receive exactly one record");
            Throws<IOException>(() => writer.Write(record));
            Assert(File.ReadLines(writer.JsonlPath).Count() == 1, "duplicate immutable record modified the JSONL ledger");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static Task TestAcceptanceReportWriter()
    {
        var temp = CreateTestDirectory();
        try
        {
            var runtime = new AcceptanceRuntime();
            var session = runtime.BeginSession(TimeSpan.FromMinutes(5));
            var evidence = new AcceptanceEvidenceWriter(temp);
            foreach (var record in CreateCompleteAcceptanceRecords(session.SessionId))
            {
                evidence.Write(record);
            }
            runtime.EndSession(session.SessionId, session.Token);
            var readiness = new ProductReadinessTracker(Path.Combine(temp, "product-readiness.json"));
            var result = new AcceptanceReportWriter(temp).Write(
                session,
                evidence.JsonlPath,
                new string('a', 64),
                readiness);
            Assert(result.Report.ReportStatus == "fail" && result.Report.P0Total == 40 &&
                   result.Report.P0Pass == 19 && result.Report.P0Fail == 0 &&
                   result.Report.P0NotEvaluated == 21,
                "physical evidence was not mapped to the explicit 40-gate release matrix");
            Assert(result.Report.DerivedReadiness.AllPass &&
                   !readiness.Snapshot.RequiredUserFlowGatesPass &&
                   readiness.Snapshot.AcceptanceReportSha256 is null,
                "derived six-gate display incorrectly became release authority");
            Assert(result.Report.RunRecordCount == 32,
                "acceptance report record count differs from the required physical matrix");

            var duplicateRoot = Path.Combine(temp, "duplicate-cases");
            var duplicateRuntime = new AcceptanceRuntime();
            var duplicateSession = duplicateRuntime.BeginSession(TimeSpan.FromMinutes(5));
            var duplicateEvidence = new AcceptanceEvidenceWriter(duplicateRoot);
            var duplicateRecords = CreateCompleteAcceptanceRecords(duplicateSession.SessionId).Take(2).ToArray();
            duplicateEvidence.Write(duplicateRecords[0]);
            duplicateEvidence.Write(duplicateRecords[1] with { CaseId = duplicateRecords[0].CaseId });
            duplicateRuntime.EndSession(duplicateSession.SessionId, duplicateSession.Token);
            Throws<InvalidDataException>(() => new AcceptanceReportWriter(duplicateRoot).Write(
                duplicateSession,
                duplicateEvidence.JsonlPath,
                new string('a', 64),
                new ProductReadinessTracker(Path.Combine(duplicateRoot, "product-readiness.json"))));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static Task TestHandyTransactionReceipt()
    {
        var temp = CreateTestDirectory();
        try
        {
            var receiptPath = Path.Combine(temp, "handy-transaction.json");
            var settingsPath = Path.Combine(temp, "settings_store.json");
            var backupPath = settingsPath + ".20260808T120000000Z.before-apply.abcdef01.bak";
            var result = new HandyConfigurationApplyResult(
                settingsPath,
                backupPath,
                new string('A', 64),
                new string('B', 64),
                DateTimeOffset.Parse("2026-08-08T12:00:00Z"));
            HandyTransactionReceiptStore.Save(receiptPath, result, previousTranslatedHotkey: null, appliedTranslatedHotkey: "alt+space");

            var raw = File.ReadAllText(receiptPath);
            Assert(!raw.Contains("token", StringComparison.OrdinalIgnoreCase), "Handy receipt contains a token field");
            var loaded = HandyTransactionReceiptStore.Load(receiptPath) ?? throw new Exception("Handy receipt was not loaded");
            Assert(loaded.SettingsPath == settingsPath && loaded.BackupPath == backupPath, "Handy receipt paths changed");
            Assert(loaded.AppliedSha256 == new string('B', 64), "Handy receipt applied hash changed");

            HandyTransactionReceiptStore.ArchiveRestored(receiptPath);
            Assert(!File.Exists(receiptPath), "restored Handy receipt was not archived");
            Assert(Directory.GetFiles(temp, "handy-transaction.json.restored.*.json").Length == 1,
                "restored Handy receipt archive is missing");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static async Task TestHandyRecoveryCli()
    {
        var temp = CreateTestDirectory();
        var originalOutput = Console.Out;
        try
        {
            var data = Path.Combine(temp, "bridge-data");
            var paths = Paths.FromDataDirectory(data);
            var config = BridgeConfig.CreateDefault();
            BridgeConfig.SaveAtomic(paths.ConfigPath, config);
            var token = new SecretStore(paths.SecretPath).LoadOrCreateBearerToken();
            var settingsPath = WriteSyntheticHandySettings(Path.Combine(temp, "handy"), schemaVersion: 2);
            var originalBytes = File.ReadAllBytes(settingsPath);
            using var output = new StringWriter();
            Console.SetOut(output);

            var analyzeExit = await HandyConfigCommand.RunAsync(
            [
                "analyze",
                "--bridge-data-dir", data,
                "--settings", settingsPath,
                "--hotkey", "Alt+Space"
            ]);
            var analyzeJson = output.ToString();
            Assert(analyzeExit == 0 && analyzeJson.Contains("\"can_apply\": true", StringComparison.Ordinal),
                "Handy recovery CLI dry-run did not return an applicable plan");
            Assert(!analyzeJson.Contains(token, StringComparison.Ordinal), "Handy recovery CLI exposed the bearer token");
            Assert(File.ReadAllBytes(settingsPath).SequenceEqual(originalBytes), "Handy recovery dry-run changed settings");

            output.GetStringBuilder().Clear();
            var applyExit = await HandyConfigCommand.RunAsync(
            [
                "apply",
                "--bridge-data-dir", data,
                "--settings", settingsPath
            ]);
            Assert(applyExit == 10 && output.ToString().Contains("INVALID_REQUEST", StringComparison.Ordinal),
                "Handy recovery CLI did not require explicit apply confirmation");
            Assert(File.ReadAllBytes(settingsPath).SequenceEqual(originalBytes), "unconfirmed Handy recovery apply changed settings");
            Assert(Directory.GetFiles(Path.GetDirectoryName(settingsPath)!, "settings_store.json.*.bak").Length == 0,
                "unconfirmed Handy recovery apply created a backup");
        }
        finally
        {
            Console.SetOut(originalOutput);
            Directory.Delete(temp, recursive: true);
        }
    }

    private static Task TestLegacyDataMigration()
    {
        var temp = CreateTestDirectory();
        try
        {
            var legacy = Path.Combine(temp, "legacy");
            var current = Paths.FromDataDirectory(Path.Combine(temp, "current"));
            Directory.CreateDirectory(Path.Combine(legacy, "logs"));
            var configBytes = Encoding.UTF8.GetBytes("{\"schema_version\":3}");
            var secretBytes = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
            File.WriteAllBytes(Path.Combine(legacy, "config.json"), configBytes);
            File.WriteAllBytes(Path.Combine(legacy, "secret.dpapi"), secretBytes);
            File.WriteAllText(Path.Combine(legacy, "logs", "bridge.jsonl"), "LEGACY_POTENTIAL_CONTENT");

            var result = LegacyDataMigration.CopyIfNeeded(legacy, current);
            Assert(result.Status == "copied" && result.ConfigCopied && result.SecretCopied, "legacy config/secret were not copied");
            Assert(File.ReadAllBytes(current.ConfigPath).SequenceEqual(configBytes), "legacy config copy is not byte exact");
            Assert(File.ReadAllBytes(current.SecretPath).SequenceEqual(secretBytes), "legacy secret copy is not byte exact");
            Assert(File.Exists(Path.Combine(legacy, "config.json")) && File.Exists(Path.Combine(legacy, "secret.dpapi")),
                "legacy data was moved or deleted");
            Assert(!Directory.Exists(current.LogDirectory), "legacy logs were migrated into the new privacy boundary");
            Assert(LegacyDataMigration.CopyIfNeeded(legacy, current).Status == "current_present",
                "repeat legacy migration did not stop at current data");

            var partialLegacy = Path.Combine(temp, "partial-legacy");
            var partialCurrent = Paths.FromDataDirectory(Path.Combine(temp, "partial-current"));
            Directory.CreateDirectory(partialLegacy);
            File.WriteAllText(Path.Combine(partialLegacy, "config.json"), "{}");
            Assert(ThrowsBridge(() => LegacyDataMigration.CopyIfNeeded(partialLegacy, partialCurrent)).ErrorCode == "CONFIGURATION_INVALID",
                "partial legacy state was not rejected");
            Assert(!File.Exists(partialCurrent.ConfigPath) && !File.Exists(partialCurrent.SecretPath),
                "partial legacy state was mixed into current data");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static async Task TestNativeFraming()
    {
        await using var stream = new MemoryStream();
        var envelope = ExtensionHello("Привет");
        await NativeFraming.WriteEnvelopeAsync(stream, envelope, CancellationToken.None);
        stream.Position = 0;
        var read = await NativeFraming.ReadEnvelopeAsync(stream, CancellationToken.None);
        Assert(read is not null, "message missing");
        var readEnvelope = read ?? throw new Exception("message missing");
        Assert(readEnvelope.Type == "hello", "type mismatch");
        Assert(readEnvelope.Payload["supported_features"]?[0]?.GetValue<string>() == "Привет", "utf8 mismatch");
    }

    private static async Task TestNativeFramingRelayEnvelope()
    {
        await using var inbound = new MemoryStream();
        var envelope = ExtensionHello("Привет");
        await NativeFraming.WriteEnvelopeAsync(inbound, envelope, CancellationToken.None);
        inbound.Position = 0;

        var relayed = await NativeFraming.ReadEnvelopeAsync(inbound, CancellationToken.None)
                      ?? throw new Exception("relayed message missing");

        await using var outbound = new MemoryStream();
        await NativeFraming.WriteEnvelopeAsync(outbound, relayed, CancellationToken.None);
        outbound.Position = 0;

        var read = await NativeFraming.ReadEnvelopeAsync(outbound, CancellationToken.None)
                   ?? throw new Exception("round-tripped message missing");
        Assert(read.Payload["supported_features"]?[0]?.GetValue<string>() == "Привет", "relay payload mismatch");
    }

    private static Task TestNativeProtocolStrictFields()
    {
        var valid = NativeProtocolJson.Serialize(ExtensionHello("protocol-v2"));
        var node = JsonNode.Parse(valid)!.AsObject();
        node["unexpected"] = true;
        Throws<BridgeException>(() => NativeProtocolJson.Deserialize(Encoding.UTF8.GetBytes(node.ToJsonString())));

        const string duplicate = """
        {"protocol_version":"2.0","message_id":"11111111-1111-4111-8111-111111111111","type":"heartbeat","type":"heartbeat","sent_at":"2026-08-08T12:00:00Z","payload":{"extension_version":"0.5.0.1","instance_id":"onmgjhfgdnlociaogdkfmgmcmfnbjgeh"}}
        """;
        Throws<BridgeException>(() => NativeProtocolJson.Deserialize(Encoding.UTF8.GetBytes(duplicate)));
        return Task.CompletedTask;
    }

    private static Task TestNativeProtocolResultProvenance()
    {
        var result = ProtocolEnvelope.Create("result", new JsonObject
        {
            ["request_id"] = "11111111-1111-4111-8111-111111111111",
            ["generation_id"] = "22222222-2222-4222-8222-222222222222",
            ["model_id"] = BridgeConstants.ChromiumLocalModelId,
            ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
            ["translated_text"] = "Hello",
            ["source_chars"] = 6,
            ["result_chars"] = 5,
            ["duration_ms"] = 7,
            ["normalization_version"] = "1",
            ["transport_route"] = "chromium_translator_api"
        });
        var bytes = NativeProtocolJson.Serialize(result);
        Assert(NativeProtocolJson.Deserialize(bytes).Type == "result", "valid result rejected");
        result.Payload["transport_route"] = "isolated_edge_playwright";
        Throws<BridgeException>(() => NativeProtocolJson.Serialize(result));
        return Task.CompletedTask;
    }

    private static Task TestNativeProtocolSchemaMatchesRuntime()
    {
        var schemaPath = FindRepositoryFile(Path.Combine("schemas", "native-protocol.schema.v2.json"));
        var aliasPath = FindRepositoryFile(Path.Combine("schemas", "native-protocol.schema.json"));
        var schema = JsonNode.Parse(File.ReadAllText(schemaPath))?.AsObject()
                     ?? throw new Exception("protocol schema is not an object");
        var alias = JsonNode.Parse(File.ReadAllText(aliasPath))?.AsObject()
                    ?? throw new Exception("protocol schema alias is not an object");
        Assert(alias["$ref"]?.GetValue<string>() == "native-protocol.schema.v2.json", "protocol schema alias is stale");

        var messageField = typeof(ProtocolEnvelope).GetField("MessageTypes", BindingFlags.Static | BindingFlags.NonPublic)
                           ?? throw new Exception("runtime protocol message set was not found");
        var runtimeTypes = ((IEnumerable<string>?)messageField.GetValue(null) ?? throw new Exception("runtime protocol message set is invalid"))
            .Order(StringComparer.Ordinal).ToArray();
        var schemaTypes = schema["properties"]?["type"]?["enum"]?.AsArray()
            .Select(node => node?.GetValue<string>() ?? "")
            .Order(StringComparer.Ordinal).ToArray() ?? [];
        Assert(runtimeTypes.SequenceEqual(schemaTypes, StringComparer.Ordinal), "protocol schema/runtime message types differ");

        var requestId = "11111111-1111-4111-8111-111111111111";
        var generationId = "22222222-2222-4222-8222-222222222222";
        var fixtures = new (string Type, string Definition, JsonObject Payload)[]
        {
            ("hello", "extensionHello", ExtensionHello("schema-v2").Payload),
            ("hello", "nativeHostHello", HostHelloPayload(NativePipeDiscovery.Create())),
            ("capabilities", "capabilities", new JsonObject
            {
                ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                ["browser_version"] = "151.0.7922.108",
                ["document_context"] = "service_worker",
                ["language_pair_state"] = "available",
                ["error_code"] = null,
                ["api_present"] = true,
                ["warm_latency_ms"] = null
            }),
            ("initialize", "initialize", new JsonObject
            {
                ["request_id"] = requestId,
                ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                ["source_language"] = BridgeConstants.SourceLanguage,
                ["target_language"] = BridgeConstants.TargetLanguage
            }),
            ("translate", "translate", new JsonObject
            {
                ["request_id"] = requestId,
                ["generation_id"] = generationId,
                ["model_id"] = BridgeConstants.ChromiumLocalModelId,
                ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                ["source_language"] = BridgeConstants.SourceLanguage,
                ["target_language"] = BridgeConstants.TargetLanguage,
                ["source_text"] = "Тест",
                ["deadline_utc"] = "2026-08-08T12:00:00Z",
                ["normalization_version"] = "1"
            }),
            ("cancel", "cancel", new JsonObject { ["request_id"] = requestId, ["reason"] = "user_cancelled" }),
            ("result", "result", new JsonObject
            {
                ["request_id"] = requestId,
                ["generation_id"] = generationId,
                ["model_id"] = BridgeConstants.ChromiumLocalModelId,
                ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                ["translated_text"] = "Test",
                ["source_chars"] = 4,
                ["result_chars"] = 4,
                ["duration_ms"] = 9,
                ["normalization_version"] = "1",
                ["transport_route"] = "chromium_translator_api"
            }),
            ("error", "error", new JsonObject
            {
                ["request_id"] = requestId,
                ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                ["error_code"] = "TRANSLATOR_API_UNAVAILABLE",
                ["retryable"] = false,
                ["classification"] = "terminal",
                ["user_message_ru"] = "Недоступно."
            }),
            ("diagnostic", "diagnostic", new JsonObject
            {
                ["request_id"] = requestId,
                ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                ["phase"] = "complete",
                ["error_code"] = null,
                ["retryable"] = null,
                ["duration_ms"] = 9,
                ["source_chars"] = 4,
                ["result_chars"] = 4,
                ["manual_gate"] = null,
                ["terminal_status"] = "completed"
            }),
            ("heartbeat", "heartbeat", new JsonObject
            {
                ["extension_version"] = "0.5.0.1",
                ["instance_id"] = BridgeConstants.ExtensionId
            })
        };

        foreach (var fixture in fixtures)
        {
            var envelope = ProtocolEnvelope.Create(fixture.Type, fixture.Payload);
            _ = NativeProtocolJson.Deserialize(NativeProtocolJson.Serialize(envelope));
            AssertProtocolDefinitionMatches(schema, fixture.Definition, fixture.Payload);
        }
        return Task.CompletedTask;
    }

    private static async Task TestNativeFramingRejectsMalformed()
    {
        await using var zero = new MemoryStream(new byte[4]);
        await ThrowsAsync<BridgeException>(() => NativeFraming.ReadEnvelopeAsync(zero, CancellationToken.None));

        var oversizedPrefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(oversizedPrefix, NativeFraming.MaxInboundBytes + 1);
        await using var oversized = new MemoryStream(oversizedPrefix);
        await ThrowsAsync<BridgeException>(() => NativeFraming.ReadEnvelopeAsync(oversized, CancellationToken.None));

        var truncatedBytes = new byte[6];
        BinaryPrimitives.WriteInt32LittleEndian(truncatedBytes.AsSpan(0, 4), 10);
        await using var truncated = new MemoryStream(truncatedBytes);
        await ThrowsAsync<EndOfStreamException>(() => NativeFraming.ReadEnvelopeAsync(truncated, CancellationToken.None));
    }

    private static Task TestNativeDiscoveryAndHandshake()
    {
        var temp = CreateTestDirectory();
        try
        {
            var first = NativePipeDiscovery.Create();
            var second = NativePipeDiscovery.Create();
            Assert(first.PipeName != second.PipeName, "pipe identity is not random per session");
            Assert(first.Challenge != second.Challenge, "handshake challenge is not random per session");
            Assert(Convert.FromBase64String(first.Challenge).Length == 32, "challenge entropy mismatch");
            var path = Path.Combine(temp, "native-session.json");
            NativePipeDiscovery.WriteAtomic(path, first);
            Assert(NativePipeDiscovery.Read(path) == first, "discovery round trip mismatch");

            if (OperatingSystem.IsWindows())
            {
                using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                var currentUser = identity.User ?? throw new Exception("current SID missing");
                var security = new FileInfo(path).GetAccessControl();
                Assert(security.AreAccessRulesProtected, "discovery ACL still inherits access");
                var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>()
                    .ToArray();
                Assert(rules.Length > 0 && rules.All(rule => Equals(rule.IdentityReference, currentUser)), "discovery ACL grants another principal");
            }

            var hello = HostHelloPayload(first);
            Assert(NativeHostHandshake.IsValidRelayHello(hello, first), "valid relay hello rejected");
            foreach (var (key, value) in new[]
                     {
                         ("origin", (JsonNode?)"chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"),
                         ("challenge", (JsonNode?)second.Challenge),
                         ("build_id", (JsonNode?)"0.4.0-impostor")
                     })
            {
                var impostor = hello.DeepClone().AsObject();
                impostor[key] = value;
                Assert(!NativeHostHandshake.IsValidRelayHello(impostor, first), $"wrong {key} was accepted");
            }

            var duplicate = File.ReadAllText(path).Insert(1, $"\"pipe_name\":{JsonSerializer.Serialize(first.PipeName)},");
            File.WriteAllText(path, duplicate);
            Throws<BridgeException>(() => NativePipeDiscovery.Read(path));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static async Task TestNativeHostHubLifecycle()
    {
        var temp = CreateTestDirectory();
        var paths = new BridgePaths(
            temp,
            Path.Combine(temp, "config.json"),
            Path.Combine(temp, "secret.dpapi"),
            Path.Combine(temp, "logs"),
            Path.Combine(temp, "support-bundles"),
            Path.Combine(temp, "native-session.json"));
        try
        {
            var logger = new SafeLogger(paths.LogDirectory);
            await using (var hub = new NativeHostHub(BridgeConfig.CreateDefault(), logger, paths))
            {
                hub.Start();
                await WaitUntilAsync(() => File.Exists(paths.NativeDiscoveryPath), "native discovery was not written");
                var discovery = NativePipeDiscovery.Read(paths.NativeDiscoveryPath);
                using var client = new NamedPipeClientStream(
                    ".",
                    discovery.PipeName,
                    PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await client.ConnectAsync(3000);
                await NativeFraming.WriteEnvelopeAsync(client, ProtocolEnvelope.Create("hello", HostHelloPayload(discovery)), CancellationToken.None);
                await NativeFraming.WriteEnvelopeAsync(client, ExtensionHello("protocol-v2"), CancellationToken.None);
                await WaitUntilAsync(() => hub.ExtensionInstanceId == BridgeConstants.ExtensionId, "extension hello was not accepted");
                await Task.Delay(100);
                Assert(!File.ReadAllText(logger.LogPath).Contains("\"state\":\"accept_failed\"", StringComparison.Ordinal),
                    "native accept loop retried while the single allowed connection was active");

                var initialize = hub.InitializeAsync(CancellationToken.None);
                var initializeEnvelope = await ReadPipeEnvelopeAsync(client);
                Assert(initializeEnvelope.Type == "initialize", "initialize command missing");
                await NativeFraming.WriteEnvelopeAsync(client, ProtocolEnvelope.Create("capabilities", new JsonObject
                {
                    ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                    ["browser_version"] = "Edge/151.0",
                    ["document_context"] = "service_worker",
                    ["language_pair_state"] = "available",
                    ["error_code"] = null,
                    ["api_present"] = true,
                    ["warm_latency_ms"] = 12
                }), CancellationToken.None);
                await initialize.WaitAsync(TimeSpan.FromSeconds(3));
                Assert(hub.CurrentSnapshot.Readiness == "ready", "available local language pair did not map to ready");

                var job = new TranslationJob(
                    RequestId(90),
                    BridgeConstants.ChromiumLocalModelId,
                    BridgeConstants.ChromiumLocalProviderId,
                    BridgeConstants.SourceLanguage,
                    BridgeConstants.TargetLanguage,
                    "Привет",
                    DateTimeOffset.UtcNow.AddSeconds(10));
                var translation = hub.TranslateAsync(job, CancellationToken.None);
                var translateEnvelope = await ReadPipeEnvelopeAsync(client);
                Assert(translateEnvelope.Type == "translate", "translate command missing");
                var generationId = translateEnvelope.Payload["generation_id"]!.GetValue<string>();
                await NativeFraming.WriteEnvelopeAsync(client, ProtocolEnvelope.Create("result", new JsonObject
                {
                    ["request_id"] = job.RequestId,
                    ["generation_id"] = generationId,
                    ["model_id"] = job.ModelId,
                    ["provider_id"] = job.ProviderId,
                    ["translated_text"] = "Hello",
                    ["source_chars"] = job.SourceText.Length,
                    ["result_chars"] = 5,
                    ["duration_ms"] = 9,
                    ["normalization_version"] = "1",
                    ["transport_route"] = "chromium_translator_api"
                }), CancellationToken.None);
                var translated = await translation.WaitAsync(TimeSpan.FromSeconds(3));
                Assert(translated.Success && translated.TranslatedText == "Hello", "local result did not round trip");

                var disconnectJob = job with { RequestId = RequestId(91), DeadlineUtc = DateTimeOffset.UtcNow.AddSeconds(10) };
                var pending = hub.TranslateAsync(disconnectJob, CancellationToken.None);
                Assert((await ReadPipeEnvelopeAsync(client)).Type == "translate", "disconnect test request missing");
                client.Dispose();
                var disconnected = await pending.WaitAsync(TimeSpan.FromSeconds(3));
                Assert(disconnected.ErrorCode == "EXTENSION_NOT_CONNECTED", "pending request lost exact disconnect error");
            }
            Assert(!File.Exists(paths.NativeDiscoveryPath), "native discovery was not deleted on shutdown");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static Task TestStateMachine()
    {
        var state = new RequestStateMachine();
        state.TransitionTo(RequestState.Validated);
        state.TransitionTo(RequestState.Queued);
        state.TransitionTo(RequestState.WaitingForProvider);
        state.TransitionTo(RequestState.StartingBrowser);
        state.TransitionTo(RequestState.LoadingPage);
        state.TransitionTo(RequestState.VerifyingPage);
        state.TransitionTo(RequestState.SubmittingSource);
        state.TransitionTo(RequestState.SourceVerified);
        state.TransitionTo(RequestState.WaitingForResult);
        state.TransitionTo(RequestState.StabilizingResult);
        state.TransitionTo(RequestState.ValidatingResult);
        state.TransitionTo(RequestState.Completed);
        Assert(state.IsTerminal, "completed must be terminal");
        Throws<BridgeException>(() => state.TransitionTo(RequestState.Failed));
        return Task.CompletedTask;
    }

    private static Task TestTerminalCache()
    {
        var now = new DateTimeOffset(2026, 8, 8, 12, 0, 0, TimeSpan.Zero);
        var cache = new BoundedTerminalCache(2, TimeSpan.FromSeconds(10));
        Assert(cache.TryMarkTerminal("a", now), "a not inserted");
        Assert(cache.TryMarkTerminal("b", now), "b not inserted");
        Assert(cache.Contains("a", now), "a not found");
        Assert(cache.TryMarkTerminal("c", now), "c not inserted");
        Assert(cache.Contains("a", now), "recently used a was evicted");
        Assert(!cache.Contains("b", now), "least recently used b was not evicted");
        Assert(cache.Contains("c", now), "c not found");
        Assert(!cache.Contains("a", now.AddSeconds(11)), "ttl did not expire a");
        Assert(cache.Count == 0, "expired cache entries remain");
        return Task.CompletedTask;
    }

    private static async Task TestCoordinatorBoundedFifo()
    {
        var temp = CreateTestDirectory();
        try
        {
            var config = BridgeConfig.CreateDefault();
            config.Bridge.QueueLimit = 2;
            var web = new ControlledProvider(BridgeConstants.GoogleTranslateWebProviderId, BridgeConstants.GoogleTranslateWebModelId);
            var local = new ControlledProvider(BridgeConstants.ChromiumLocalProviderId, BridgeConstants.ChromiumLocalModelId, autoComplete: true);
            await using var coordinator = new TranslationCoordinator(config, [web, local], new SafeLogger(temp));

            var first = coordinator.TranslateAsync(Job(1), CancellationToken.None);
            Assert((await web.NextStartedAsync()).RequestId == RequestId(1), "first request did not start");
            var second = coordinator.TranslateAsync(Job(2), CancellationToken.None);
            var third = coordinator.TranslateAsync(Job(3), CancellationToken.None);
            await WaitUntilAsync(() => coordinator.Snapshot.QueueDepth == 3, "queue did not reach one active plus two waiting");
            var overflow = await coordinator.TranslateAsync(Job(4), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
            Assert(overflow.ErrorCode == "QUEUE_FULL", "overflow was not rejected");

            web.Complete(RequestId(1), "one");
            Assert((await first.WaitAsync(TimeSpan.FromSeconds(2))).Success, "first request failed");
            Assert((await web.NextStartedAsync()).RequestId == RequestId(2), "second request violated FIFO");
            web.Complete(RequestId(2), "two");
            Assert((await second.WaitAsync(TimeSpan.FromSeconds(2))).Success, "second request failed");
            Assert((await web.NextStartedAsync()).RequestId == RequestId(3), "third request violated FIFO");
            web.Complete(RequestId(3), "three");
            Assert((await third.WaitAsync(TimeSpan.FromSeconds(2))).Success, "third request failed");
            await WaitUntilAsync(() => coordinator.Snapshot.QueueDepth == 0, "queue did not drain");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static async Task TestCoordinatorCancellation()
    {
        var temp = CreateTestDirectory();
        try
        {
            var config = BridgeConfig.CreateDefault();
            var web = new ControlledProvider(
                BridgeConstants.GoogleTranslateWebProviderId,
                BridgeConstants.GoogleTranslateWebModelId,
                ignoreCancellation: true);
            var local = new ControlledProvider(BridgeConstants.ChromiumLocalProviderId, BridgeConstants.ChromiumLocalModelId, autoComplete: true);
            await using var coordinator = new TranslationCoordinator(config, [web, local], new SafeLogger(temp));
            using var cancellation = new CancellationTokenSource();
            var job = Job(10);
            var pending = coordinator.TranslateAsync(job, cancellation.Token);
            await web.NextStartedAsync();
            cancellation.Cancel();
            var cancelled = await pending.WaitAsync(TimeSpan.FromSeconds(2));
            Assert(cancelled.ErrorCode == "TRANSLATION_CANCELLED", "request did not cancel");
            await WaitUntilAsync(() => web.CancelledRequestIds.Contains(job.RequestId), "provider cancel was not propagated");

            web.Complete(job.RequestId, "late");
            await WaitUntilAsync(() => coordinator.Snapshot.QueueDepth == 0, "late provider work did not terminate");
            var replay = await coordinator.TranslateAsync(job, CancellationToken.None);
            Assert(replay.ErrorCode == "TRANSLATION_STALE_RESULT", "terminal request reactivated");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static Task TestProtectedSpans()
    {
        var source = "Открой https://example.test/a?q=1 и C:\\Temp\\demo.txt, напиши qa@example.test и ${output}.";
        var protectedText = TextProtector.Protect(source);
        Assert(protectedText.Placeholders.Count >= 4, "expected protected spans");
        Assert(protectedText.Placeholders.Keys.All(key => key.All(char.IsLetterOrDigit)), "placeholders should be alphanumeric only");
        var translated = protectedText.Text.Replace("Открой", "Open", StringComparison.Ordinal);
        var restored = TextProtector.Restore(protectedText, translated);
        Assert(restored.Contains("https://example.test/a?q=1", StringComparison.Ordinal), "url missing");
        Assert(restored.Contains("C:\\Temp\\demo.txt", StringComparison.Ordinal), "path missing");
        Assert(restored.Contains("qa@example.test", StringComparison.Ordinal), "email missing");
        Assert(restored.Contains("${output}", StringComparison.Ordinal), "placeholder missing");
        return Task.CompletedTask;
    }

    private static Task TestProtectedSpanCorruption()
    {
        var protectedText = TextProtector.Protect("Путь C:\\Temp\\demo.txt");
        Throws<BridgeException>(() => TextProtector.Restore(protectedText, "Path was changed"));
        return Task.CompletedTask;
    }

    private static Task TestProtectedSpanTolerantRestore()
    {
        var protectedText = TextProtector.Protect("Напиши qa@example.test сегодня.");
        var placeholder = protectedText.Placeholders.Keys.Single();
        var spacedLower = string.Join(" ", placeholder.ToLowerInvariant().ToCharArray());
        var restored = TextProtector.Restore(protectedText, $"Write {spacedLower} today.");
        Assert(restored.Contains("qa@example.test", StringComparison.Ordinal), "tolerant placeholder restore failed");
        return Task.CompletedTask;
    }

    private static async Task TestHttpModelsRequiresAuth()
    {
        await using var fixture = await ServerFixture.CreateAsync();
        using var client = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl.Replace("/v1", "", StringComparison.Ordinal)) };
        var response = await client.GetAsync("/v1/models");
        Assert(response.StatusCode == HttpStatusCode.Unauthorized, "missing token should be rejected");
    }

    private static async Task TestHttpModelsSuccess()
    {
        await using var fixture = await ServerFixture.CreateAsync();
        using var client = fixture.CreateClient();
        var response = await client.GetAsync("/v1/models");
        Assert(response.StatusCode == HttpStatusCode.OK, "models should succeed");
        var body = await response.Content.ReadAsStringAsync();
        Assert(body.Contains(BridgeConstants.SelectedModelId, StringComparison.Ordinal), "selected model missing");
        Assert(body.Contains(BridgeConstants.GoogleTranslateWebModelId, StringComparison.Ordinal), "web model missing");
        Assert(body.Contains(BridgeConstants.ChromiumLocalModelId, StringComparison.Ordinal), "local model missing");
        Assert(!body.Contains(BridgeConstants.LegacyModelId, StringComparison.Ordinal), "legacy model must be hidden");
    }

    private static async Task TestHttpHealthAndReadiness()
    {
        await using var fixture = await ServerFixture.CreateAsync();
        using var anonymous = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl.Replace("/v1", "", StringComparison.Ordinal)) };
        var health = await anonymous.GetAsync("/health");
        Assert(health.StatusCode == HttpStatusCode.OK, "health should be public");
        var healthJson = JsonNode.Parse(await health.Content.ReadAsStringAsync())!.AsObject();
        Assert(healthJson.ContainsKey("status") && healthJson.ContainsKey("product") && healthJson.ContainsKey("version") &&
               healthJson["provider_route"]?.GetValue<string>() == BridgeConstants.GoogleTranslateWebProviderId &&
               healthJson["acceptance_mode_active"]?.GetValue<bool>() == false,
            "health did not expose the required metadata-only runtime identity");
        var healthText = healthJson.ToJsonString();
        Assert(!healthText.Contains("token", StringComparison.OrdinalIgnoreCase) &&
               !healthText.Contains("source_text", StringComparison.OrdinalIgnoreCase) &&
               !healthText.Contains("translated_text", StringComparison.OrdinalIgnoreCase) &&
               !healthText.Contains("user_path", StringComparison.OrdinalIgnoreCase),
            "health exposed sensitive runtime data");

        var anonymousReadiness = await anonymous.GetAsync("/v1/readiness");
        Assert(anonymousReadiness.StatusCode == HttpStatusCode.Unauthorized, "readiness must require auth");
        using var authorized = fixture.CreateClient();
        var readiness = await authorized.GetAsync("/v1/readiness");
        Assert(readiness.StatusCode == HttpStatusCode.OK, "authorized readiness failed");
        var readinessJson = JsonNode.Parse(await readiness.Content.ReadAsStringAsync())!;
        Assert(readinessJson["global_ready"]?.GetValue<bool>() == false, "unproven global readiness must be false");
        Assert(readinessJson["gates"]?["fail_closed"]?.GetValue<string>() == "not_evaluated", "fail-closed gate was overstated");
    }

    private static async Task TestHttpGlobalReadiness()
    {
        var standaloneBooleans = new ProductReadinessSnapshot
        {
            HandyDetected = "pass",
            HandyConfigured = "pass",
            TranslatedHotkeyConfigured = "pass",
            TranslatedHotkeyTested = "pass",
            FailClosedProven = "pass",
            LastEndToEndSmoke = "pass"
        };
        Assert(!standaloneBooleans.RequiredUserFlowGatesPass,
            "standalone readiness booleans were treated as acceptance authority");
        var complete = standaloneBooleans with
        {
            AcceptanceSessionId = Guid.NewGuid(),
            AcceptanceReportSha256 = new string('a', 64),
            LedgerId = "owner-test-ledger",
            LedgerEntrySha256 = new string('b', 64)
        };
        complete.Validate();
        await using var fixture = await ServerFixture.CreateAsync(
            dispatcher: new ReadyDispatcher(),
            productReadiness: new StaticReadinessSource(complete));
        using var client = fixture.CreateClient();
        var readiness = await client.GetAsync("/v1/readiness");
        var json = JsonNode.Parse(await readiness.Content.ReadAsStringAsync())!;
        Assert(json["global_ready"]?.GetValue<bool>() == true, "complete selected-provider and user-flow matrix was not ready");
        Assert(json["gates"]?["translated_hotkey"]?.GetValue<string>() == "pass", "combined hotkey gate was not ready");
    }

    private static async Task TestHttpAdmissionBounded()
    {
        var dispatcher = new BlockingDispatcher();
        await using var fixture = await ServerFixture.CreateAsync(
            configure: config => config.Bridge.HttpConcurrencyLimit = 1,
            dispatcher: dispatcher);
        using var firstClient = fixture.CreateClient();
        using var secondClient = fixture.CreateClient();
        var body = JsonContent("""
        {"model":"translated-dictation-selected-ru-en","messages":[{"role":"user","content":"Первый"}]}
        """);
        var first = firstClient.PostAsync("/v1/chat/completions", body);
        await dispatcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));

        var second = await secondClient.PostAsync("/v1/chat/completions", JsonContent("""
        {"model":"translated-dictation-selected-ru-en","messages":[{"role":"user","content":"Второй"}]}
        """)).WaitAsync(TimeSpan.FromSeconds(3));
        Assert(second.StatusCode == HttpStatusCode.ServiceUnavailable, "admission overflow was not rejected");
        Assert((await second.Content.ReadAsStringAsync()).Contains("HTTP_ADMISSION_FULL", StringComparison.Ordinal), "admission error code missing");

        dispatcher.Complete("first");
        Assert((await first.WaitAsync(TimeSpan.FromSeconds(3))).StatusCode == HttpStatusCode.OK, "admitted request did not finish");
    }

    private static async Task TestHttpDeadlineCancellation()
    {
        var dispatcher = new BlockingDispatcher();
        await using var fixture = await ServerFixture.CreateAsync(
            configure: config => config.Bridge.RequestTimeoutMs = 1000,
            dispatcher: dispatcher);
        using var client = fixture.CreateClient();
        var response = await client.PostAsync("/v1/chat/completions", JsonContent("""
        {"model":"translated-dictation-selected-ru-en","messages":[{"role":"user","content":"Таймаут"}]}
        """)).WaitAsync(TimeSpan.FromSeconds(4));
        Assert(response.StatusCode == HttpStatusCode.GatewayTimeout, "deadline status mismatch");
        Assert(await dispatcher.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2)), "provider did not observe cancellation");
    }

    private static async Task TestHttpLimitsAndStrictJson()
    {
        await using var fixture = await ServerFixture.CreateAsync(configure: config => config.Bridge.MaxHeaderBytes = 1024);
        using var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Add("X-Large-Test", new string('x', 1400));
        var oversizedHeader = await client.GetAsync("/v1/models");
        Assert(oversizedHeader.StatusCode == HttpStatusCode.RequestHeaderFieldsTooLarge, "oversized header was not rejected");

        using var strictClient = fixture.CreateClient();
        foreach (var json in new[]
                 {
                     "{\"model\":\"translated-dictation-selected-ru-en\",\"model\":\"translated-dictation-selected-ru-en\",\"messages\":[{\"role\":\"user\",\"content\":\"x\"}]}",
                     "{\"model\":\"translated-dictation-selected-ru-en\",\"messages\":[{\"role\":\"user\",\"content\":\"x\"}],\"surprise\":true}",
                     "{\"model\":\"translated-dictation-selected-ru-en\",\"messages\":[{\"role\":\"user\",\"content\":\"x\",\"extra\":1}]}",
                     "{\"model\":\"translated-dictation-selected-ru-en\",\"messages\":[{\"role\":\"user\",\"content\":\"x\"}],\"stream\":true}"
                 })
        {
            var response = await strictClient.PostAsync("/v1/chat/completions", JsonContent(json));
            Assert(response.StatusCode == HttpStatusCode.BadRequest, "invalid chat JSON was accepted");
        }
    }

    private static async Task TestHttpChatSuccess()
    {
        await using var fixture = await ServerFixture.CreateAsync(job =>
        {
            Assert(job.ModelId == BridgeConstants.SelectedModelId, "selected model not forwarded");
            Assert(job.ProviderId == BridgeConstants.GoogleTranslateWebProviderId, "default provider not forwarded");
            return TranslationOutcome.Ok($"EN:{job.SourceText}", TimeSpan.Zero, TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(2));
        });
        using var client = fixture.CreateClient();
        var body = JsonSerializer.Serialize(new
        {
            model = BridgeConstants.ModelId,
            messages = new[] { new { role = "user", content = "Привет" } },
            reasoning_effort = "none"
        });
        var response = await client.PostAsync("/v1/chat/completions", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert(response.StatusCode == HttpStatusCode.OK, "chat should succeed");
        var text = await response.Content.ReadAsStringAsync();
        var parsed = JsonNode.Parse(text)!;
        Assert(parsed["choices"]?[0]?["message"]?["content"]?.GetValue<string>() == "EN:Привет", "translated content missing");
    }

    private static async Task TestHttpAcceptanceFault()
    {
        var runtime = new AcceptanceRuntime();
        var session = runtime.BeginSession(TimeSpan.FromMinutes(5));
        runtime.BeginCase(
            session.SessionId,
            session.Token,
            "http.web-disabled",
            BridgeConstants.GoogleTranslateWebProviderId,
            AcceptanceFaultIds.WebDisabled);
        var providerCalls = 0;
        await using var fixture = await ServerFixture.CreateAsync(
            handler: job =>
            {
                providerCalls++;
                return TranslationOutcome.Ok(job.SourceText, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
            },
            acceptanceRuntime: runtime);
        using var client = fixture.CreateClient();
        using (var anonymous = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl.Replace("/v1", "", StringComparison.Ordinal)) })
        {
            var health = JsonNode.Parse(await (await anonymous.GetAsync("/health")).Content.ReadAsStringAsync())!;
            Assert(health["acceptance_mode_active"]?.GetValue<bool>() == true,
                "health did not expose active acceptance mode");
        }
        var body = JsonSerializer.Serialize(new
        {
            model = BridgeConstants.ModelId,
            messages = new[] { new { role = "user", content = "Синтетический отказ" } }
        });
        var response = await client.PostAsync(
            "/v1/chat/completions",
            new StringContent(body, Encoding.UTF8, "application/json"));
        Assert(response.StatusCode != HttpStatusCode.OK, "acceptance fault returned a successful completion");
        Assert(providerCalls == 0, "acceptance fault reached the real provider");
        var snapshot = runtime.CompleteCase(session.SessionId, session.Token);
        Assert(snapshot.Requests.Count == 1 && snapshot.Terminals.Count == 1,
            "HTTP acceptance metadata did not correlate exactly one request and terminal");
        Assert(snapshot.Requests[0].SourceHash.Length == 64 &&
               snapshot.Requests[0].SourceHash != "Синтетический отказ" &&
               snapshot.Terminals[0].ErrorCode == "WEB_PROVIDER_DISABLED",
            "HTTP acceptance metadata leaked content or lost the terminal error");
        runtime.EndSession(session.SessionId, session.Token);
    }

    private static async Task TestHttpDirectModelsSelectProviders()
    {
        var seen = new List<string>();
        await using var fixture = await ServerFixture.CreateAsync(job =>
        {
            seen.Add($"{job.ModelId}:{job.ProviderId}");
            return TranslationOutcome.Ok("ok", TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
        });
        using var client = fixture.CreateClient();

        foreach (var model in new[] { BridgeConstants.GoogleTranslateWebModelId, BridgeConstants.ChromiumLocalModelId })
        {
            var body = JsonSerializer.Serialize(new
            {
                model,
                messages = new[] { new { role = "user", content = "Привет" } }
            });
            var response = await client.PostAsync("/v1/chat/completions", new StringContent(body, Encoding.UTF8, "application/json"));
            Assert(response.StatusCode == HttpStatusCode.OK, $"direct model {model} should succeed");
        }

        Assert(seen.Contains($"{BridgeConstants.GoogleTranslateWebModelId}:{BridgeConstants.GoogleTranslateWebProviderId}"), "web route missing");
        Assert(seen.Contains($"{BridgeConstants.ChromiumLocalModelId}:{BridgeConstants.ChromiumLocalProviderId}"), "local route missing");
    }

    private static async Task TestHttpLegacyAlias()
    {
        await using var fixture = await ServerFixture.CreateAsync(job =>
        {
            Assert(job.ModelId == BridgeConstants.SelectedModelId, "legacy alias must normalize to selected model");
            Assert(job.ProviderId == BridgeConstants.GoogleTranslateWebProviderId, "legacy alias must use selected provider");
            return TranslationOutcome.Ok("ok", TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
        });
        using var client = fixture.CreateClient();
        var response = await client.PostAsync("/v1/chat/completions", JsonContent("""
        {"model":"chrome-translator-ru-en","messages":[{"role":"user","content":"Привет"}]}
        """));
        Assert(response.StatusCode == HttpStatusCode.OK, "legacy alias should remain accepted for migration");
    }

    private static Task TestProviderProvenanceMismatch()
    {
        var ok = new JsonObject { ["provider_id"] = BridgeConstants.GoogleTranslateWebProviderId };
        var provider = ProviderProvenance.RequireMatchingProvider(ok, BridgeConstants.GoogleTranslateWebProviderId);
        Assert(provider == BridgeConstants.GoogleTranslateWebProviderId, "provider id not returned");

        Throws<BridgeException>(() => ProviderProvenance.RequireMatchingProvider([], BridgeConstants.GoogleTranslateWebProviderId));
        Throws<BridgeException>(() => ProviderProvenance.RequireMatchingProvider(
            new JsonObject { ["provider_id"] = BridgeConstants.ChromiumLocalProviderId },
            BridgeConstants.GoogleTranslateWebProviderId));
        return Task.CompletedTask;
    }

    private static async Task TestHttpChatRejectsEmpty()
    {
        await using var fixture = await ServerFixture.CreateAsync();
        using var client = fixture.CreateClient();
        var response = await client.PostAsync("/v1/chat/completions", JsonContent("""
        {"model":"translated-dictation-selected-ru-en","messages":[{"role":"user","content":"   "}]}
        """));
        Assert(response.StatusCode == HttpStatusCode.BadRequest, "empty source should be bad request");
    }

    private static async Task TestHttpChatRejectsUnsupportedModel()
    {
        await using var fixture = await ServerFixture.CreateAsync();
        using var client = fixture.CreateClient();
        var response = await client.PostAsync("/v1/chat/completions", JsonContent("""
        {"model":"gpt-test","messages":[{"role":"user","content":"Привет"}]}
        """));
        Assert(response.StatusCode == HttpStatusCode.BadRequest, "unsupported model should be rejected");
    }

    private static async Task TestHttpChatRejectsMultipleUserMessages()
    {
        await using var fixture = await ServerFixture.CreateAsync();
        using var client = fixture.CreateClient();
        var response = await client.PostAsync("/v1/chat/completions", JsonContent("""
        {"model":"translated-dictation-selected-ru-en","messages":[{"role":"user","content":"Раз"},{"role":"user","content":"Два"}]}
        """));
        Assert(response.StatusCode == HttpStatusCode.BadRequest, "multiple user messages should be rejected");
    }

    private static Task TestErrorCatalog()
    {
        foreach (var code in new[]
                 {
                     "HANDY_NOT_FOUND", "HANDY_CONFIGURATION_INVALID", "HANDY_CONFIG_CHANGED", "HANDY_PATCH_REQUIRED",
                     "HANDY_TRANSACTION_FAILED", "HANDY_RESTORE_FAILED", "HANDY_RUNNING", "HOTKEY_CONFLICT_ALT_SPACE",
                     "EDGE_NOT_FOUND", "WEB_PROVIDER_DISABLED", "WEB_RUNTIME_POLICY_INVALID", "WEB_BROWSER_LAUNCH_FAILED",
                     "WEB_BROWSER_CRASHED", "WEB_PAGE_LOAD_FAILED", "WEB_SERVICE_UNAVAILABLE", "WEB_CONSENT_REQUIRED",
                     "WEB_CAPTCHA_REQUIRED", "WEB_UNUSUAL_TRAFFIC", "WEB_SIGN_IN_ATTENTION_REQUIRED",
                     "WEB_INPUT_STRATEGY_INVALID", "WEB_LANGUAGE_CONTROLS_UNVERIFIED", "WEB_LAYOUT_AMBIGUOUS",
                     "WEB_ORIGIN_MISMATCH", "WEB_SOURCE_LAYOUT_UNSUPPORTED", "WEB_TARGET_LAYOUT_UNSUPPORTED",
                     "WEB_SOURCE_READBACK_MISMATCH", "WEB_RESULT_AMBIGUOUS", "WEB_RESULT_WITNESS_MISMATCH",
                     "WEB_STALE_RESULT", "WEB_WITNESS_TARGET_MISSING", "WEB_WITNESS_TARGET_AMBIGUOUS",
                     "WEB_WITNESS_RESULT_MISSING", "WEB_WITNESS_RESULT_AMBIGUOUS", "LOCAL_PROVIDER_DISABLED",
                     "LOCAL_API_UNAVAILABLE", "LOCAL_LANGUAGE_PAIR_UNAVAILABLE", "LOCAL_LANGUAGE_PACK_REQUIRED",
                     "LOCAL_LANGUAGE_PACK_DOWNLOAD_FAILED", "LOCAL_INITIALIZATION_FAILED", "EXTENSION_NOT_CONNECTED",
                     "BRIDGE_AUTH_FAILED", "HTTP_ADMISSION_FULL", "HTTP_HEADERS_TOO_LARGE", "QUEUE_FULL",
                     "TRANSLATION_TIMEOUT", "PROVIDER_PROVENANCE_MISMATCH", "PLACEHOLDER_INTEGRITY_FAILED",
                     "SUPPORT_BUNDLE_CONTENT_REJECTED"
                 })
        {
            Assert(ErrorCatalog.All.ContainsKey(code), $"{code} missing");
        }

        return Task.CompletedTask;
    }

    private static Task TestNativeHostConstants()
    {
        Assert(BridgeConstants.ExtensionOrigin.StartsWith("chrome-extension://", StringComparison.Ordinal), "origin scheme");
        Assert(!BridgeConstants.ExtensionOrigin.Contains('*', StringComparison.Ordinal), "origin wildcard");
        Assert(BridgeConstants.ExtensionId.Length == 32, "extension id length");
        return Task.CompletedTask;
    }

    private static void AssertSchemaObjectMatchesRuntime(JsonObject schema, JsonObject runtime, string context)
    {
        var properties = schema["properties"]?.AsObject()
                         ?? throw new Exception($"{context} schema properties are missing");
        var schemaKeys = properties.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
        var runtimeKeys = runtime.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
        var requiredKeys = schema["required"]?.AsArray()
            .Select(node => node?.GetValue<string>() ?? "")
            .Order(StringComparer.Ordinal).ToArray() ?? [];
        Assert(schema["additionalProperties"]?.GetValue<bool>() == false, $"{context} schema permits unknown fields");
        Assert(schemaKeys.SequenceEqual(runtimeKeys, StringComparer.Ordinal), $"{context} schema/runtime fields differ");
        Assert(schemaKeys.SequenceEqual(requiredKeys, StringComparer.Ordinal), $"{context} schema does not require every runtime field");

        foreach (var (key, value) in runtime)
        {
            if (value is not JsonObject childRuntime)
            {
                continue;
            }
            var childSchema = properties[key]?.AsObject()
                              ?? throw new Exception($"{context}.{key} schema is missing");
            AssertSchemaObjectMatchesRuntime(childSchema, childRuntime, $"{context}.{key}");
        }
    }

    private static void AssertNoDuplicateFields(JsonElement element, string context)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                Assert(names.Add(property.Name), $"{context} contains duplicate field '{property.Name}'");
                AssertNoDuplicateFields(property.Value, $"{context}.{property.Name}");
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                AssertNoDuplicateFields(item, $"{context}[{index++}]");
            }
        }
    }

    private static void AssertProtocolDefinitionMatches(JsonObject schema, string definitionName, JsonObject payload)
    {
        var definition = schema["$defs"]?[definitionName]?.AsObject()
                         ?? throw new Exception($"protocol definition {definitionName} is missing");
        var properties = definition["properties"]?.AsObject()
                         ?? throw new Exception($"protocol definition {definitionName} properties are missing");
        var propertyKeys = properties.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
        var requiredKeys = definition["required"]?.AsArray()
            .Select(node => node?.GetValue<string>() ?? "")
            .Order(StringComparer.Ordinal).ToArray() ?? [];
        var payloadKeys = payload.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
        Assert(definition["additionalProperties"]?.GetValue<bool>() == false,
            $"protocol definition {definitionName} permits unknown fields");
        Assert(propertyKeys.SequenceEqual(requiredKeys, StringComparer.Ordinal),
            $"protocol definition {definitionName} has optional undeclared runtime fields");
        Assert(propertyKeys.SequenceEqual(payloadKeys, StringComparer.Ordinal),
            $"protocol definition {definitionName} differs from runtime payload");
    }

    private static string FindRepositoryFile(string relativePath)
    {
        foreach (var seed in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var current = new DirectoryInfo(Path.GetFullPath(seed));
            while (current is not null)
            {
                var candidate = Path.Combine(current.FullName, relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                current = current.Parent;
            }
        }
        throw new FileNotFoundException("Repository test file was not found.", relativePath);
    }

    private static StringContent JsonContent(string json) => new(json, Encoding.UTF8, "application/json");

    private static ProtocolEnvelope ExtensionHello(string feature) => ProtocolEnvelope.Create("hello", new JsonObject
    {
        ["extension_version"] = "0.5.0.1",
        ["protocol_version"] = BridgeConstants.ProtocolVersion,
        ["instance_id"] = BridgeConstants.ExtensionId,
        ["supported_features"] = new JsonArray(feature)
    });

    private static JsonObject HostHelloPayload(NativePipeDiscoveryRecord discovery) => new()
    {
        ["application_version"] = BridgeConstants.ProductVersion,
        ["protocol_version"] = BridgeConstants.ProtocolVersion,
        ["origin"] = BridgeConstants.ExtensionOrigin,
        ["process_id"] = 1234,
        ["challenge"] = discovery.Challenge,
        ["build_id"] = BridgeConstants.ProductVersion,
        ["features"] = new JsonArray("stdio-native-messaging", "named-pipe-relay")
    };

    private static async Task<ProtocolEnvelope> ReadPipeEnvelopeAsync(Stream stream)
    {
        return await NativeFraming.ReadEnvelopeAsync(stream, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(3))
            ?? throw new Exception("pipe envelope missing");
    }

    private static string CreateTestDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "handy-dual-translator-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static HandyConfigurationRequest SyntheticHandyRequest(
        string settingsPath,
        string bearerToken = "synthetic-secret-token-do-not-log") =>
        new(
            settingsPath,
            "http://127.0.0.1:48731/v1",
            bearerToken);

    private static string WriteSyntheticHandySettings(string directory, int schemaVersion)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings_store.json");
        var json = $$"""
        {
          "settings": {
            "settings_schema_version": {{schemaVersion}},
            "bindings": {
              "transcribe": {
                "id": "transcribe",
                "current_binding": "space",
                "sentinel": "keep-ordinary-binding"
              },
              "transcribe_with_post_process": {
                "id": "transcribe_with_post_process",
                "current_binding": "ctrl+shift+space",
                "sentinel": "keep-translated-binding"
              }
            },
            "selected_model": "gigaam-v3",
            "selected_microphone": "Synthetic Microphone",
            "clamshell_microphone": null,
            "selected_output_device": "Synthetic Speakers",
            "paste_method": "ctrl_v",
            "clipboard_handling": "dont_modify",
            "history_limit": 100,
            "recording_retention_period": "preserve_limit",
            "experimental_enabled": false,
            "post_process_enabled": false,
            "post_process_provider_id": "openai",
            "post_process_providers": [
              {
                "id": "openai",
                "label": "OpenAI",
                "base_url": "https://api.openai.com/v1",
                "allow_base_url_edit": false,
                "models_endpoint": "/models",
                "supports_structured_output": true
              },
              {
                "id": "custom",
                "label": "Old Custom",
                "base_url": "http://127.0.0.1:9999/v1",
                "allow_base_url_edit": true,
                "models_endpoint": "/models",
                "supports_structured_output": true,
                "sentinel": "keep-custom-provider-extra"
              }
            ],
            "post_process_api_keys": {
              "openai": "existing-provider-secret",
              "custom": "old-custom-secret"
            },
            "post_process_models": {
              "openai": "existing-model",
              "custom": "old-custom-model"
            },
            "post_process_prompts": [
              {
                "id": "default",
                "name": "Keep prompt",
                "prompt": "Keep this prompt",
                "sentinel": "keep-prompt-extra"
              }
            ],
            "post_process_selected_prompt_id": "default",
            "post_processing_failure_policy": "insert_original",
            "unrelated": {
              "deep": ["keep", 42, { "flag": true }]
            }
          },
          "store_sentinel": "keep-root-data"
        }
        """;
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    private static string RequestId(int value) => $"00000000-0000-4000-8000-{value:D12}";

    private static TranslationJob Job(int value) => new(
        RequestId(value),
        BridgeConstants.GoogleTranslateWebModelId,
        BridgeConstants.GoogleTranslateWebProviderId,
        BridgeConstants.SourceLanguage,
        BridgeConstants.TargetLanguage,
        $"Источник {value}",
        DateTimeOffset.UtcNow.AddSeconds(10));

    private static IReadOnlyList<ProductReadinessP0Gate> CreatePassP0Gates() =>
        Enumerable.Range(1, 40).Select(number => new ProductReadinessP0Gate
        {
            Id = $"P0-{number:D2}",
            Status = P0GateState.Pass,
            EvidenceLocators = [$"evidence/P0-{number:D2}.json"],
            ArtifactIdentities = [new string('a', 64)],
            CaseIds = [],
            RunIds = [],
            Reason = "Synthetic authority fixture for strict report/ledger validation."
        }).ToArray();

    private static AcceptanceRunRecord CreateAcceptanceRunRecord()
    {
        var now = DateTimeOffset.UtcNow;
        var sourceHash = new string('a', 64);
        var resultHash = new string('b', 64);
        var requestId = Guid.NewGuid();
        return new AcceptanceRunRecord(
            "3.0",
            AcceptanceFingerprint.Algorithm,
            new string('9', 64),
            Guid.NewGuid(),
            "web.standard.001",
            Guid.NewGuid(),
            now,
            now.AddMilliseconds(25),
            new AcceptanceCandidateIdentity(
                BridgeConstants.ProductVersion,
                new string('c', 40),
                new string('d', 40),
                new string('e', 64),
                new string('f', 64),
                new string('1', 64),
                new string('2', 64),
                new string('3', 64),
                new string('4', 64),
                new string('5', 64),
                new string('8', 64),
                new string('6', 64)),
            new AcceptanceEnvironmentRecord(
                Environment.OSVersion.VersionString,
                "test-edge",
                "owner_current_account",
                "insertion_probe",
                "multiline"),
            new AcceptanceRouteRecord(
                BridgeConstants.GoogleTranslateWebProviderId,
                BridgeConstants.SelectedModelId,
                false,
                "browser_input"),
            new AcceptanceHandyRecord(
                "0.9.4",
                "ctrl+space",
                "alt+space",
                "block",
                CreateHandyTelemetry(sourceHash, resultHash, requestId),
                []),
            new AcceptanceHotkeyRecord(
                true,
                "global_shortcut",
                false,
                1,
                1,
                1,
                false,
                "alt+space",
                "alt+space",
                true,
                1),
            new AcceptanceFocusRecord(
                new string('7', 64),
                new string('7', 64),
                true,
                0,
                0,
                false,
                [new AcceptanceForegroundEventRecord(1, new string('7', 64), true, false)]),
            new AcceptanceRequestRecord(
                requestId,
                Guid.NewGuid(),
                1,
                1,
                sourceHash,
                resultHash,
                sourceHash,
                resultHash,
                sourceHash,
                resultHash,
                resultHash,
                "1",
                true),
            new AcceptanceInsertionRecord(1, resultHash, 19, false, 5_000),
            new AcceptanceTargetWitnessRecord(
                "insertion_probe", "probe_delta", new string('7', 64), new string('8', 64),
                true, new string('c', 64), new string('d', 64), resultHash, 1, false),
            new AcceptanceContentBindingRecord(
                "physical_marker", sourceHash, sourceHash, true, null, null),
            new AcceptanceUiWitnessRecord(
                false, false, false, false, null, null, null, null,
                false, false, null, null),
            new AcceptanceFaultRecord(AcceptanceFaultIds.None, true, true),
            new AcceptanceOutcomeRecord("success", null, false, "pass",
                "Authoritative translated success fixture."),
            new AcceptancePrivacyRecord(),
            new AcceptanceEvidenceRecord(null, null, null, ["acceptance/runs/web.standard.001.json"]));
    }

    private static AcceptanceHandyTelemetryRecord CreateHandyTelemetry(
        string sourceHmac,
        string resultHmac,
        Guid? requestId,
        bool postProcess = true,
        bool failure = false,
        string? errorCode = null)
    {
        var eventCount = postProcess ? 8 : 6;
        return new AcceptanceHandyTelemetryRecord
        {
            ChannelAuthenticated = true,
            EventIds = Enumerable.Range(0, eventCount).Select(_ => Guid.NewGuid()).ToArray(),
            RecordingSessionId = Guid.NewGuid(),
            TriggerOrigin = "global_shortcut",
            BindingCanonical = postProcess ? "alt+space" : "ctrl+space",
            Mode = postProcess ? "transcribe_with_post_process" : "transcribe",
            GlobalShortcutCallbackCount = 1,
            RecordingStartedCount = 1,
            PostprocessRequestCount = postProcess ? 1 : 0,
            FirstTriggerMonotonicMilliseconds = 1,
            LastTriggerMonotonicMilliseconds = 2,
            RepeatDetected = false,
            SelectedDeviceHmac = sourceHmac,
            SampleRate = 48_000,
            Channels = 1,
            CapturedSamples = 48_000,
            AudioDurationMilliseconds = 1_000,
            ZeroSample = false,
            CaptureStopReason = "shortcut_release",
            AsrHmac = sourceHmac,
            AsrChars = 17,
            AsrModelId = "gigaam-v3",
            AsrModelVersion = "test",
            AsrSuccess = true,
            ContentLane = "physical_marker",
            MarkerHmac = sourceHmac,
            MarkerMatched = true,
            PostprocessRequestId = postProcess ? requestId : null,
            PostprocessSourceHmac = postProcess ? sourceHmac : null,
            PostprocessSuccess = postProcess ? !failure : null,
            PostprocessErrorCode = failure ? errorCode : null,
            PostprocessResultHmac = postProcess && !failure ? resultHmac : null,
            FallbackUsed = postProcess ? false : null,
            PasteAttemptCount = failure ? 0 : 1,
            PasteCompletionCount = failure ? 0 : 1,
            PasteResultHmac = failure ? null : postProcess ? resultHmac : sourceHmac,
            PasteMethodId = failure ? null : "clipboard_paste",
            InsertionSequence = failure ? null : 1,
            NotificationEventCount = failure ? 1 : 0,
            RecoveryEventCount = failure ? 1 : 0,
            NotificationErrorCode = failure ? errorCode : null,
            RecoverySourceHmac = failure ? sourceHmac : null
        };
    }

    private static IReadOnlyList<AcceptanceRunRecord> CreateCompleteAcceptanceRecords(Guid sessionId)
    {
        var sourceHash = new string('a', 64);
        var resultHash = new string('b', 64);
        var template = CreateAcceptanceRunRecord() with
        {
            SessionId = sessionId,
            Evidence = new AcceptanceEvidenceRecord(null, null, null, ["acceptance/test.json"])
        };
        var records = new List<AcceptanceRunRecord>();
        AcceptanceRunRecord Fresh(AcceptanceRunRecord record, string caseId)
        {
            Guid? requestId = record.Request.RequestId.HasValue ? Guid.NewGuid() : null;
            return record with
            {
                RunId = Guid.NewGuid(),
                CaseId = caseId,
                SessionId = sessionId,
                StartedAt = DateTimeOffset.UtcNow,
                CompletedAt = DateTimeOffset.UtcNow.AddMilliseconds(10),
                Request = record.Request with
                {
                    RequestId = requestId,
                    GenerationId = record.Request.GenerationId.HasValue ? Guid.NewGuid() : null
                },
                Handy = record.Handy with
                {
                    Telemetry = record.Handy.Telemetry with
                    {
                        EventIds = record.Handy.Telemetry.EventIds.Select(_ => Guid.NewGuid()).ToArray(),
                        RecordingSessionId = Guid.NewGuid(),
                        PostprocessRequestId = requestId
                    }
                },
                Evidence = new AcceptanceEvidenceRecord(null, null, null, [$"acceptance/runs/{caseId}.json"])
            };
        }

        records.Add(Fresh(template, "hotkey.candidate.01"));
        for (var index = 1; index <= 19; index++)
        {
            records.Add(Fresh(template, $"web.physical.{index:D2}"));
        }
        for (var index = 1; index <= 3; index++)
        {
            var ordinary = template with
            {
                Route = new AcceptanceRouteRecord("ordinary_handy", null, false, "handy_local_asr"),
                Handy = template.Handy with
                {
                    Telemetry = CreateHandyTelemetry(sourceHash, resultHash, null, postProcess: false)
                },
                Request = new AcceptanceRequestRecord(
                    null, null, 0, 0, null, null, null, null, null, null, null, null, null),
                Insertion = new AcceptanceInsertionRecord(1, sourceHash, 17, false, 5_000),
                TargetWitness = template.TargetWitness with { DeltaHmac = sourceHash },
                Hotkey = template.Hotkey with
                {
                    RequestCount = 0,
                    RequestedBinding = "ctrl+space",
                    EffectiveBinding = "ctrl+space"
                }
            };
            records.Add(Fresh(ordinary, $"ordinary.{index:D2}"));
        }
        for (var index = 1; index <= 3; index++)
        {
            records.Add(Fresh(template with
            {
                Route = new AcceptanceRouteRecord(
                    BridgeConstants.ChromiumLocalProviderId,
                    BridgeConstants.SelectedModelId,
                    false,
                    "translator_api")
            }, $"local.physical.{index:D2}"));
        }
        foreach (var fault in new[]
                 {
                     AcceptanceFaultIds.WebDisabled,
                     AcceptanceFaultIds.WebTimeout,
                     AcceptanceFaultIds.WebEmptyResult,
                     AcceptanceFaultIds.LocalUnavailable,
                     AcceptanceFaultIds.NativeDisconnect,
                     AcceptanceFaultIds.CancelThenLateResult
                 })
        {
            var requestId = Guid.NewGuid();
            var errorCode = fault switch
            {
                AcceptanceFaultIds.WebDisabled => "WEB_PROVIDER_DISABLED",
                AcceptanceFaultIds.WebTimeout => "TRANSLATION_TIMEOUT",
                AcceptanceFaultIds.WebEmptyResult => "TRANSLATION_EMPTY_RESULT",
                AcceptanceFaultIds.LocalUnavailable => "LOCAL_LANGUAGE_PAIR_UNAVAILABLE",
                AcceptanceFaultIds.NativeDisconnect => "EXTENSION_NOT_CONNECTED",
                _ => "TRANSLATION_CANCELLED"
            };
            var providerId = fault is AcceptanceFaultIds.LocalUnavailable or AcceptanceFaultIds.NativeDisconnect
                ? BridgeConstants.ChromiumLocalProviderId
                : BridgeConstants.GoogleTranslateWebProviderId;
            var faultRecord = template with
            {
                Route = new AcceptanceRouteRecord(
                    providerId,
                    BridgeConstants.SelectedModelId,
                    false,
                    providerId == BridgeConstants.GoogleTranslateWebProviderId ? "browser_input" : "translator_api"),
                Handy = template.Handy with
                {
                    Telemetry = CreateHandyTelemetry(sourceHash, resultHash, requestId, failure: true, errorCode: errorCode)
                },
                Request = new AcceptanceRequestRecord(
                    requestId, Guid.NewGuid(), 1, 1, sourceHash, null, sourceHash, null,
                    null, null, null, "1", null),
                Fault = new AcceptanceFaultRecord(fault, true, true),
                Insertion = new AcceptanceInsertionRecord(0, null, 0, false, 20_000),
                TargetWitness = template.TargetWitness with
                {
                    ObjectiveReadback = true,
                    BeforeHmac = sourceHash,
                    AfterHmac = sourceHash,
                    DeltaHmac = null,
                    LogicalInsertionCount = 0,
                    OwnerConfirmationSupplementary = true
                },
                UiWitness = new AcceptanceUiWitnessRecord(
                    true, true, true, true, new string('7', 64), new string('8', 64),
                    "post_process_failure", errorCode, true, true, 100, 110),
                Outcome = new AcceptanceOutcomeRecord(
                    "blocked", errorCode, false, "pass",
                    "Authoritative fail-closed fixture.")
            };
            records.Add(Fresh(faultRecord, $"fault.{fault["accept.".Length..]}"));
        }
        return records;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string message)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new Exception(message);
            }
            await Task.Delay(10);
        }
    }

    private static string ReadArchiveEntry(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static BridgeException ThrowsBridge(Action action)
    {
        try
        {
            action();
        }
        catch (BridgeException exception)
        {
            return exception;
        }

        throw new Exception($"Expected {nameof(BridgeException)}.");
    }

    private static async Task ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static async Task ThrowsAsync<T>(Func<Task<ProtocolEnvelope?>> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private static async Task TestWebProviderIdleShutdown()
    {
        var config = BridgeConfig.CreateDefault().GoogleTranslateWeb;
        config.IdleShutdownSeconds = 1;
        var logger = new SafeLogger(Path.Combine(Path.GetTempPath(), "hlctb-tests", Guid.NewGuid().ToString("N")));
        var engine = new IdleTestEngine();
        await using var provider = new GoogleTranslateWebIsolatedProvider(config, logger, engine);
        var outcome = await provider.TranslateAsync(new TranslationJob(
            Guid.NewGuid().ToString("D"),
            BridgeConstants.GoogleTranslateWebModelId,
            BridgeConstants.GoogleTranslateWebProviderId,
            BridgeConstants.SourceLanguage,
            BridgeConstants.TargetLanguage,
            "synthetic",
            DateTimeOffset.UtcNow.AddSeconds(5)), CancellationToken.None);

        Assert(outcome.Success, "fake isolated translation failed");
        await engine.ResetObserved.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert(engine.ResetCalls == 1, "idle shutdown did not reset the isolated runtime exactly once");
        Assert(!engine.IsReady, "idle shutdown left the fake runtime ready");
    }

    private static async Task TestWebProviderSerializesPrewarm()
    {
        var config = BridgeConfig.CreateDefault().GoogleTranslateWeb;
        var logger = new SafeLogger(Path.Combine(Path.GetTempPath(), "hlctb-tests", Guid.NewGuid().ToString("N")));
        var engine = new SerializedPrewarmTestEngine();
        await using var provider = new GoogleTranslateWebIsolatedProvider(config, logger, engine);

        var prewarm = provider.InitializeAsync(CancellationToken.None);
        await engine.InitializeEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var translation = provider.TranslateAsync(new TranslationJob(
            Guid.NewGuid().ToString("D"),
            BridgeConstants.GoogleTranslateWebModelId,
            BridgeConstants.GoogleTranslateWebProviderId,
            BridgeConstants.SourceLanguage,
            BridgeConstants.TargetLanguage,
            "synthetic",
            DateTimeOffset.UtcNow.AddSeconds(5)), CancellationToken.None);

        await Task.Delay(100);
        Assert(engine.TranslateCalls == 0, "translation entered the isolated engine while startup prewarm was active");
        engine.AllowInitialize.TrySetResult(true);
        await prewarm;
        var outcome = await translation;

        Assert(outcome.Success, "translation failed after serialized startup prewarm");
        Assert(engine.MaximumConcurrentCalls == 1, "startup prewarm and translation overlapped inside the isolated engine");
    }

    private static async Task TestWebProviderRouteEvidenceReadiness()
    {
        var config = BridgeConfig.CreateDefault().GoogleTranslateWeb;
        var logger = new SafeLogger(Path.Combine(Path.GetTempPath(), "hlctb-tests", Guid.NewGuid().ToString("N")));
        var engine = new IdleTestEngine();
        await engine.ResetAsync(CancellationToken.None);

        config.RouteEvidenceId = $"interactive-self-test/{BridgeConstants.ProductVersion}/{Guid.NewGuid():D}";
        await using var provider = new GoogleTranslateWebIsolatedProvider(config, logger, engine);
        Assert(provider.CurrentSnapshot.Readiness == "ready",
            "protected route evidence was discarded only because the isolated runtime was idle");

        config.RouteEvidenceId = null;
        Assert(provider.CurrentSnapshot.Readiness == "not_started",
            "provider without protected route evidence was reported ready while the runtime was idle");

        config.RouteEvidenceId = $"interactive-self-test/0.5.0-alpha.3/{Guid.NewGuid():D}";
        Assert(provider.CurrentSnapshot.Readiness == "not_started",
            "route evidence from a different application version was accepted");

        config.RouteEvidenceId = $"interactive-self-test/{BridgeConstants.ProductVersion}/not-a-generation-id";
        Assert(provider.CurrentSnapshot.Readiness == "not_started",
            "malformed route evidence was accepted");
    }

    private static async Task TestIsolatedContextCloseGate()
    {
        var config = BridgeConfig.CreateDefault().GoogleTranslateWeb;
        await using var manager = new IsolatedContextManager(config, new EdgeRuntimeFactory(config));

        await manager.CloseAsync();

        var calls = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var page = TrackingDispatchProxy.Create<IPage>("page", calls);
        var context = TrackingDispatchProxy.Create<IBrowserContext>("context", calls);
        var browser = TrackingDispatchProxy.Create<IBrowser>("browser", calls);
        var playwright = TrackingDispatchProxy.Create<IPlaywright>("playwright", calls);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(IsolatedContextManager).GetField("_page", flags)!.SetValue(manager, page);
        typeof(IsolatedContextManager).GetField("_context", flags)!.SetValue(manager, context);
        typeof(IsolatedContextManager).GetField("_runtime", flags)!.SetValue(manager, new EdgeRuntime(playwright, browser));

        await manager.CloseAsync();

        Assert(calls.GetValueOrDefault("page.CloseAsync") == 1, "page close was skipped after the initial empty close");
        Assert(calls.GetValueOrDefault("context.CloseAsync") == 1, "context close was skipped after the initial empty close");
        Assert(calls.GetValueOrDefault("browser.CloseAsync") == 1, "browser close was skipped after the initial empty close");
        Assert(calls.GetValueOrDefault("playwright.Dispose") == 1, "Playwright dispose was skipped after the initial empty close");
    }

    private static async Task TestIsolatedContextRecycleKeepsRuntime()
    {
        var config = BridgeConfig.CreateDefault().GoogleTranslateWeb;
        config.ContextRecycleRequests = 1;
        await using var manager = new IsolatedContextManager(config, new EdgeRuntimeFactory(config));

        var calls = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var page = TrackingDispatchProxy.Create<IPage>("page", calls);
        var context = TrackingDispatchProxy.Create<IBrowserContext>("context", calls);
        var browser = TrackingDispatchProxy.Create<IBrowser>("browser", calls);
        var playwright = TrackingDispatchProxy.Create<IPlaywright>("playwright", calls);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var runtime = new EdgeRuntime(playwright, browser);
        typeof(IsolatedContextManager).GetField("_page", flags)!.SetValue(manager, page);
        typeof(IsolatedContextManager).GetField("_context", flags)!.SetValue(manager, context);
        typeof(IsolatedContextManager).GetField("_runtime", flags)!.SetValue(manager, runtime);

        await manager.CompleteRequestAsync(integrityFailure: false);

        Assert(calls.GetValueOrDefault("page.CloseAsync") == 1, "routine recycle did not close the completed page");
        Assert(calls.GetValueOrDefault("context.CloseAsync") == 1, "routine recycle did not close the completed context");
        Assert(calls.GetValueOrDefault("browser.CloseAsync") == 0, "routine context recycle closed the warm Edge process");
        Assert(calls.GetValueOrDefault("playwright.Dispose") == 0, "routine context recycle disposed the warm Playwright runtime");
        Assert(ReferenceEquals(typeof(IsolatedContextManager).GetField("_runtime", flags)!.GetValue(manager), runtime),
            "routine context recycle discarded the warm Edge runtime");
    }

    private sealed class ServerFixture : IAsyncDisposable
    {
        private readonly OpenAiCompatServer _server;
        private readonly string _token;

        private ServerFixture(OpenAiCompatServer server, string token, string baseUrl)
        {
            _server = server;
            _token = token;
            BaseUrl = baseUrl;
        }

        public string BaseUrl { get; }

        public static Task<ServerFixture> CreateAsync(
            Func<TranslationJob, TranslationOutcome>? handler = null,
            Action<BridgeConfig>? configure = null,
            ITranslatorDispatcher? dispatcher = null,
            IProductReadinessSource? productReadiness = null,
            IAcceptanceRuntime? acceptanceRuntime = null)
        {
            var port = GetFreePort();
            var config = BridgeConfig.CreateDefault();
            config.Bridge.Port = port;
            configure?.Invoke(config);
            config.Validate();
            var token = SecretStore.GenerateBearerToken();
            var temp = Path.Combine(Path.GetTempPath(), "hlctb-tests", Guid.NewGuid().ToString("N"));
            var logger = new SafeLogger(temp);
            var server = new OpenAiCompatServer(
                config,
                token,
                dispatcher ?? new FakeTranslatorDispatcher(handler),
                logger,
                productReadiness,
                acceptanceRuntime);
            server.Start();
            return Task.FromResult(new ServerFixture(server, token, server.BaseUrl));
        }

        public HttpClient CreateClient()
        {
            var client = new HttpClient { BaseAddress = new Uri(BaseUrl.Replace("/v1", "", StringComparison.Ordinal)) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await _server.DisposeAsync();
        }

        private static int GetFreePort()
        {
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }

    private sealed class IdleTestEngine : IIsolatedGoogleTranslateEngine
    {
        public TaskCompletionSource<bool> ResetObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ResetCalls { get; private set; }
        public bool IsReady { get; private set; } = true;
        public string BrowserVersion => "151.0-test";
        public string CurrentPhase => "test";

        public Task InitializeAsync(DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
        {
            IsReady = true;
            return Task.CompletedTask;
        }

        public Task<IsolatedWebTranslationResult> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
        {
            const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            return Task.FromResult(new IsolatedWebTranslationResult(
                "translated",
                new TranslationProvenance(
                    BridgeConstants.GoogleTranslateWebProviderId,
                    "isolated_edge_playwright",
                    "browser_input",
                    "test",
                    BrowserVersion,
                    "test-locator",
                    "test-witness",
                    hash,
                    hash,
                    hash,
                    hash,
                    "non_persistent",
                    "clear")));
        }

        public Task ResetAsync(CancellationToken cancellationToken)
        {
            ResetCalls++;
            IsReady = false;
            ResetObserved.TrySetResult(true);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SerializedPrewarmTestEngine : IIsolatedGoogleTranslateEngine
    {
        private int _activeCalls;
        private int _maximumConcurrentCalls;
        private int _translateCalls;

        public TaskCompletionSource<bool> InitializeEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> AllowInitialize { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int MaximumConcurrentCalls => Volatile.Read(ref _maximumConcurrentCalls);
        public int TranslateCalls => Volatile.Read(ref _translateCalls);
        public bool IsReady { get; private set; }
        public string BrowserVersion => "151.0-test";
        public string CurrentPhase => "test";

        public async Task InitializeAsync(DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
        {
            EnterCall();
            try
            {
                InitializeEntered.TrySetResult(true);
                await AllowInitialize.Task.WaitAsync(cancellationToken);
                IsReady = true;
            }
            finally
            {
                ExitCall();
            }
        }

        public Task<IsolatedWebTranslationResult> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
        {
            EnterCall();
            try
            {
                Interlocked.Increment(ref _translateCalls);
                const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                return Task.FromResult(new IsolatedWebTranslationResult(
                    "translated",
                    new TranslationProvenance(
                        BridgeConstants.GoogleTranslateWebProviderId,
                        "isolated_edge_playwright",
                        "browser_input",
                        "test",
                        BrowserVersion,
                        "test-locator",
                        "test-witness",
                        hash,
                        hash,
                        hash,
                        hash,
                        "non_persistent",
                        "clear")));
            }
            finally
            {
                ExitCall();
            }
        }

        public Task ResetAsync(CancellationToken cancellationToken)
        {
            IsReady = false;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private void EnterCall()
        {
            var active = Interlocked.Increment(ref _activeCalls);
            while (true)
            {
                var observed = Volatile.Read(ref _maximumConcurrentCalls);
                if (active <= observed || Interlocked.CompareExchange(ref _maximumConcurrentCalls, active, observed) == observed)
                {
                    return;
                }
            }
        }

        private void ExitCall() => Interlocked.Decrement(ref _activeCalls);
    }

    private class TrackingDispatchProxy : DispatchProxy
    {
        private string _label = string.Empty;
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _calls = null!;

        public static T Create<T>(
            string label,
            System.Collections.Concurrent.ConcurrentDictionary<string, int> calls) where T : class
        {
            var instance = DispatchProxy.Create<T, TrackingDispatchProxy>();
            var proxy = (TrackingDispatchProxy)(object)instance;
            proxy._label = label;
            proxy._calls = calls;
            return instance;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var method = targetMethod ?? throw new InvalidOperationException("Proxy method is missing.");
            _calls.AddOrUpdate($"{_label}.{method.Name}", 1, static (_, count) => count + 1);
            if (method.Name == "get_IsClosed")
            {
                return false;
            }
            if (method.Name == "get_IsConnected")
            {
                return true;
            }
            if (method.Name == "get_Version")
            {
                return "151.0-test";
            }
            if (method.ReturnType == typeof(Task))
            {
                return Task.CompletedTask;
            }
            if (method.ReturnType == typeof(void))
            {
                return null;
            }
            throw new NotSupportedException($"Unexpected proxy call {_label}.{method.Name}.");
        }
    }

    private sealed record StaticReadinessSource(ProductReadinessSnapshot Snapshot) : IProductReadinessSource;

    private sealed class ReadyDispatcher : ITranslatorDispatcher
    {
        public ReadyDispatcher()
        {
            var providers = TranslationProviders.DefaultProviderSnapshots().ToDictionary(
                pair => pair.Key,
                pair => pair.Key == BridgeConstants.GoogleTranslateWebProviderId
                    ? pair.Value with { Readiness = "ready" }
                    : pair.Value,
                StringComparer.Ordinal);
            Snapshot = new RuntimeSnapshot(
                true,
                false,
                "ready",
                0,
                null,
                BridgeConstants.GoogleTranslateWebProviderId,
                null,
                null,
                null,
                null,
                [],
                providers);
        }

        public RuntimeSnapshot Snapshot { get; }

        public Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken) =>
            Task.FromResult(TranslationOutcome.Ok("ready", TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero));
    }

    private sealed class BlockingDispatcher : ITranslatorDispatcher
    {
        private readonly TaskCompletionSource<string> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RuntimeSnapshot Snapshot { get; } = new FakeTranslatorDispatcher().Snapshot;

        public async Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
        {
            Started.TrySetResult(true);
            try
            {
                var text = await _completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return TranslationOutcome.Ok(text, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
            }
            catch (OperationCanceledException)
            {
                Cancelled.TrySetResult(true);
                throw;
            }
        }

        public void Complete(string text) => _completion.TrySetResult(text);
    }

    private sealed class ControlledProvider : ITranslationProvider
    {
        private readonly bool _autoComplete;
        private readonly bool _ignoreCancellation;
        private readonly Channel<TranslationJob> _started = Channel.CreateUnbounded<TranslationJob>();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<string>> _pending = new(StringComparer.Ordinal);
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _cancelled = new(StringComparer.Ordinal);

        public ControlledProvider(string providerId, string modelId, bool autoComplete = false, bool ignoreCancellation = false)
        {
            ProviderId = providerId;
            ModelId = modelId;
            _autoComplete = autoComplete;
            _ignoreCancellation = ignoreCancellation;
            CurrentSnapshot = new ProviderRuntimeSnapshot(providerId, providerId, "ready", null, 1, "test", "test");
        }

        public string ProviderId { get; }
        public string ModelId { get; }
        public string DisplayName => ProviderId;
        public IReadOnlyDictionary<string, object?> Capabilities { get; } = new Dictionary<string, object?>();
        public ProviderRuntimeSnapshot CurrentSnapshot { get; }
        public IReadOnlyCollection<string> CancelledRequestIds => _cancelled.Keys.ToArray();

        public Task<ProviderRuntimeSnapshot> GetReadinessAsync(CancellationToken cancellationToken) => Task.FromResult(CurrentSnapshot);
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
        {
            if (_autoComplete)
            {
                return TranslationOutcome.Ok("local", TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
            }

            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_pending.TryAdd(job.RequestId, completion))
            {
                return TranslationOutcome.Error("INVALID_REQUEST", false, TimeSpan.Zero);
            }
            await _started.Writer.WriteAsync(job, CancellationToken.None);
            try
            {
                var text = _ignoreCancellation
                    ? await completion.Task.ConfigureAwait(false)
                    : await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return TranslationOutcome.Ok(text, TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
            }
            finally
            {
                _pending.TryRemove(job.RequestId, out _);
            }
        }

        public Task<TranslationOutcome> SelfTestAsync(CancellationToken cancellationToken) =>
            Task.FromResult(TranslationOutcome.Ok("test", TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero));

        public Task CancelAsync(string requestId)
        {
            _cancelled[requestId] = 0;
            return Task.CompletedTask;
        }

        public Task<TranslationJob> NextStartedAsync() => _started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));

        public void Complete(string requestId, string text)
        {
            if (!_pending.TryGetValue(requestId, out var completion))
            {
                throw new Exception($"No pending request {requestId}.");
            }
            completion.TrySetResult(text);
        }

        public ValueTask DisposeAsync()
        {
            foreach (var completion in _pending.Values)
            {
                completion.TrySetCanceled();
            }
            _started.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
