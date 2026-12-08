using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class HandyConfigurationRequest
{
    public HandyConfigurationRequest(
        string settingsPath,
        string endpoint,
        string bearerToken,
        string modelId = BridgeConstants.SelectedModelId,
        string promptId = "handy_dual_translator_raw_output_v1",
        string promptName = "Handy Dual Translator ru-en",
        string? effectiveTranslatedHotkey = null)
    {
        SettingsPath = settingsPath;
        Endpoint = endpoint;
        BearerToken = bearerToken;
        ModelId = modelId;
        PromptId = promptId;
        PromptName = promptName;
        EffectiveTranslatedHotkey = effectiveTranslatedHotkey is null
            ? null
            : HandyHotkeyBinding.Parse(effectiveTranslatedHotkey).Canonical;
    }

    public string SettingsPath { get; }
    public string Endpoint { get; }
    public string BearerToken { get; }
    public string ModelId { get; }
    public string PromptId { get; }
    public string PromptName { get; }
    public string? EffectiveTranslatedHotkey { get; }

    public override string ToString() =>
        $"HandyConfigurationRequest(SettingsPath={SettingsPath}, Endpoint={Endpoint}, ModelId={ModelId}, BearerToken=[redacted])";
}

public sealed record HandyConfigurationChange(string Path, string Before, string After);

public sealed record HandyConfigurationPlan(
    string SettingsPath,
    int SettingsSchemaVersion,
    bool FailClosedPatchSupported,
    bool CanApply,
    string? BlockingErrorCode,
    string OriginalSha256,
    string CandidateSha256,
    IReadOnlyList<HandyConfigurationChange> Changes,
    IReadOnlyList<string> PreservedSettings);

public sealed record HandyConfigurationApplyResult(
    string SettingsPath,
    string BackupPath,
    string OriginalSha256,
    string AppliedSha256,
    DateTimeOffset AppliedAtUtc);

public sealed record HandyConfigurationRestoreResult(
    string SettingsPath,
    string BackupPath,
    string PreRestoreBackupPath,
    string RestoredSha256,
    DateTimeOffset RestoredAtUtc);

public static class HandyConfigurationTransaction
{
    private const int UnpatchedSchemaVersion = 1;
    private const int PatchedSchemaVersion = 2;
    private const string CustomProviderId = "custom";
    private const string FailurePolicy = "block";
    private const string PromptTemplate = "${output}";
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly string[] PreservedSettings =
    [
        "bindings.transcribe",
        "selected_model",
        "selected_microphone",
        "clamshell_microphone",
        "selected_output_device",
        "paste_method",
        "clipboard_handling",
        "history_limit",
        "recording_retention_period",
        "all unrelated settings"
    ];

    public static HandyConfigurationPlan Analyze(HandyConfigurationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);
        var settingsPath = ValidateSettingsPath(request.SettingsPath);
        var originalBytes = ReadFile(settingsPath, "HANDY_CONFIG_UNREADABLE");
        try
        {
            return BuildPlan(settingsPath, originalBytes, request);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(originalBytes);
        }
    }

    public static HandyConfigurationApplyResult Apply(
        HandyConfigurationRequest request,
        HandyConfigurationPlan approvedPlan)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(approvedPlan);
        ValidateRequest(request);
        var settingsPath = ValidateSettingsPath(request.SettingsPath);
        if (!PathEquals(settingsPath, approvedPlan.SettingsPath))
        {
            throw new BridgeException("HANDY_CONFIG_CHANGED", "The approved Handy settings path changed.");
        }

        if (!approvedPlan.CanApply)
        {
            throw new BridgeException(
                approvedPlan.BlockingErrorCode ?? "HANDY_CONFIGURATION_INVALID",
                "The approved Handy configuration plan is blocked.");
        }

        EnsureInstalledHandyIsStopped(settingsPath);
        var originalBytes = ReadFile(settingsPath, "HANDY_CONFIG_UNREADABLE");
        byte[]? candidateBytes = null;
        string? backupPath = null;
        var replaced = false;
        try
        {
            var originalHash = Sha256(originalBytes);
            if (!HashEquals(originalHash, approvedPlan.OriginalSha256))
            {
                throw new BridgeException("HANDY_CONFIG_CHANGED", "Handy settings changed after approval.");
            }

            var currentPlan = BuildPlan(settingsPath, originalBytes, request);
            if (!currentPlan.CanApply ||
                !HashEquals(currentPlan.CandidateSha256, approvedPlan.CandidateSha256))
            {
                throw new BridgeException("HANDY_CONFIG_CHANGED", "The approved Handy configuration candidate changed.");
            }

            var snapshot = ParseSnapshot(originalBytes);
            var candidate = BuildCandidate(snapshot, request);
            candidateBytes = Serialize(candidate.Root);
            var candidateHash = Sha256(candidateBytes);
            backupPath = CreateBackup(settingsPath, originalBytes, "before-apply");
            ReplaceAtomically(settingsPath, candidateBytes);
            replaced = true;

            var readBack = ReadFile(settingsPath, "HANDY_CONFIG_UNREADABLE");
            try
            {
                if (!HashEquals(Sha256(readBack), candidateHash))
                {
                    throw new BridgeException("HANDY_TRANSACTION_FAILED", "Handy settings readback hash mismatch.");
                }

                var verifiedPlan = BuildPlan(settingsPath, readBack, request);
                if (!verifiedPlan.CanApply || verifiedPlan.Changes.Count != 0)
                {
                    throw new BridgeException("HANDY_TRANSACTION_FAILED", "Handy settings readback is not effective.");
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(readBack);
            }

            return new HandyConfigurationApplyResult(
                settingsPath,
                backupPath,
                originalHash,
                candidateHash,
                DateTimeOffset.UtcNow);
        }
        catch (Exception applyError) when (replaced && backupPath is not null)
        {
            try
            {
                ReplaceAtomically(settingsPath, originalBytes);
                var restored = ReadFile(settingsPath, "HANDY_RESTORE_FAILED");
                try
                {
                    if (!HashEquals(Sha256(restored), Sha256(originalBytes)))
                    {
                        throw new BridgeException("HANDY_RESTORE_FAILED", "Automatic Handy rollback hash mismatch.");
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(restored);
                }
            }
            catch (Exception restoreError)
            {
                throw new BridgeException(
                    "HANDY_RESTORE_FAILED",
                    "Handy configuration failed and automatic rollback could not be verified.",
                    new AggregateException(applyError, restoreError));
            }

            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(originalBytes);
            if (candidateBytes is not null)
            {
                CryptographicOperations.ZeroMemory(candidateBytes);
            }
        }
    }

    public static HandyConfigurationRestoreResult Restore(
        string settingsPath,
        string backupPath,
        string expectedBackupSha256,
        string expectedAppliedSha256)
    {
        settingsPath = ValidateSettingsPath(settingsPath);
        backupPath = ValidateBackupPath(settingsPath, backupPath);
        EnsureInstalledHandyIsStopped(settingsPath);
        var currentBytes = ReadFile(settingsPath, "HANDY_CONFIG_UNREADABLE");
        var backupBytes = ReadFile(backupPath, "HANDY_CONFIG_UNREADABLE");
        string? preRestoreBackup = null;
        var replaced = false;
        try
        {
            if (!HashEquals(Sha256(currentBytes), expectedAppliedSha256))
            {
                throw new BridgeException("HANDY_CONFIG_CHANGED", "Handy settings changed after the recorded transaction.");
            }

            if (!HashEquals(Sha256(backupBytes), expectedBackupSha256))
            {
                throw new BridgeException("HANDY_RESTORE_FAILED", "Handy backup hash mismatch.");
            }

            _ = ParseSnapshot(backupBytes);
            preRestoreBackup = CreateBackup(settingsPath, currentBytes, "before-restore");
            ReplaceAtomically(settingsPath, backupBytes);
            replaced = true;
            var restored = ReadFile(settingsPath, "HANDY_RESTORE_FAILED");
            try
            {
                var restoredHash = Sha256(restored);
                if (!HashEquals(restoredHash, expectedBackupSha256))
                {
                    throw new BridgeException("HANDY_RESTORE_FAILED", "Restored Handy settings hash mismatch.");
                }

                return new HandyConfigurationRestoreResult(
                    settingsPath,
                    backupPath,
                    preRestoreBackup,
                    restoredHash,
                    DateTimeOffset.UtcNow);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(restored);
            }
        }
        catch when (replaced)
        {
            ReplaceAtomically(settingsPath, currentBytes);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(currentBytes);
            CryptographicOperations.ZeroMemory(backupBytes);
        }
    }

    private static HandyConfigurationPlan BuildPlan(
        string settingsPath,
        byte[] originalBytes,
        HandyConfigurationRequest request)
    {
        var snapshot = ParseSnapshot(originalBytes);
        var candidate = BuildCandidate(snapshot, request);
        var candidateBytes = Serialize(candidate.Root);
        try
        {
            var patchSupported = snapshot.SchemaVersion == PatchedSchemaVersion && snapshot.HasFailurePolicy;
            return new HandyConfigurationPlan(
                settingsPath,
                snapshot.SchemaVersion,
                patchSupported,
                patchSupported,
                patchSupported ? null : "HANDY_PATCH_REQUIRED",
                Sha256(originalBytes),
                Sha256(candidateBytes),
                candidate.Changes.AsReadOnly(),
                Array.AsReadOnly(PreservedSettings));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidateBytes);
        }
    }

    private static Candidate BuildCandidate(Snapshot snapshot, HandyConfigurationRequest request)
    {
        var root = snapshot.Root.DeepClone().AsObject();
        var settings = root["settings"]!.AsObject();
        var changes = new List<HandyConfigurationChange>();

        Set(settings, "experimental_enabled", true, "experimental_enabled", changes);
        Set(settings, "post_process_enabled", true, "post_process_enabled", changes);
        Set(settings, "post_process_provider_id", CustomProviderId, "post_process_provider_id", changes);

        var apiKeys = settings["post_process_api_keys"]!.AsObject();
        var previousToken = ReadOptionalString(apiKeys, CustomProviderId);
        if (!FixedTimeStringEquals(previousToken, request.BearerToken))
        {
            changes.Add(new HandyConfigurationChange(
                "post_process_api_keys.custom",
                string.IsNullOrEmpty(previousToken) ? "absent" : "present (redacted)",
                "present (protected bridge secret)"));
            apiKeys[CustomProviderId] = request.BearerToken;
        }

        var models = settings["post_process_models"]!.AsObject();
        Set(models, CustomProviderId, request.ModelId, "post_process_models.custom", changes);

        var providers = settings["post_process_providers"]!.AsArray();
        var customProvider = FindUniqueById(providers, CustomProviderId, "post_process_providers");
        if (customProvider is null)
        {
            customProvider = new JsonObject { ["id"] = CustomProviderId };
            providers.Add(customProvider);
        }
        Set(customProvider, "label", "Custom", "post_process_providers.custom.label", changes);
        Set(customProvider, "base_url", request.Endpoint, "post_process_providers.custom.base_url", changes);
        Set(customProvider, "allow_base_url_edit", true, "post_process_providers.custom.allow_base_url_edit", changes);
        Set(customProvider, "models_endpoint", "/models", "post_process_providers.custom.models_endpoint", changes);
        Set(customProvider, "supports_structured_output", false, "post_process_providers.custom.supports_structured_output", changes);

        var prompts = settings["post_process_prompts"]!.AsArray();
        var prompt = FindUniqueById(prompts, request.PromptId, "post_process_prompts");
        if (prompt is null)
        {
            prompt = new JsonObject { ["id"] = request.PromptId };
            prompts.Add(prompt);
        }
        Set(prompt, "name", request.PromptName, $"post_process_prompts.{request.PromptId}.name", changes);
        Set(prompt, "prompt", PromptTemplate, $"post_process_prompts.{request.PromptId}.prompt", changes);
        Set(settings, "post_process_selected_prompt_id", request.PromptId, "post_process_selected_prompt_id", changes);
        Set(settings, "post_processing_failure_policy", FailurePolicy, "post_processing_failure_policy", changes);

        if (request.EffectiveTranslatedHotkey is not null)
        {
            var ordinaryBinding = settings["bindings"]!["transcribe"]!["current_binding"]!.GetValue<string>();
            HandyHotkeyBinding.RequireDistinct(ordinaryBinding, request.EffectiveTranslatedHotkey);
            var translatedBinding = settings["bindings"]!["transcribe_with_post_process"]!.AsObject();
            Set(
                translatedBinding,
                "current_binding",
                request.EffectiveTranslatedHotkey,
                "bindings.transcribe_with_post_process.current_binding",
                changes);
        }

        return new Candidate(root, changes);
    }

    private static Snapshot ParseSnapshot(byte[] bytes)
    {
        string json;
        try
        {
            var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            json = StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException ex)
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Handy settings are not valid UTF-8.", ex);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            RejectDuplicateFields(document.RootElement, "$");
            var root = JsonNode.Parse(json)?.AsObject()
                       ?? throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Handy settings root must be an object.");
            var settings = RequireObject(root, "settings");
            var schemaVersion = RequireInt(settings, "settings_schema_version");
            if (schemaVersion is not (UnpatchedSchemaVersion or PatchedSchemaVersion))
            {
                throw new BridgeException("HANDY_VERSION_UNSUPPORTED", $"Unsupported Handy settings schema {schemaVersion}.");
            }

            var bindings = RequireObject(settings, "bindings");
            _ = RequireString(RequireObject(bindings, "transcribe"), "current_binding");
            _ = RequireString(RequireObject(bindings, "transcribe_with_post_process"), "current_binding");
            _ = RequireString(settings, "selected_model");
            _ = RequireNullableString(settings, "selected_microphone");
            _ = RequireString(settings, "paste_method");
            _ = RequireBool(settings, "experimental_enabled");
            _ = RequireBool(settings, "post_process_enabled");
            _ = RequireString(settings, "post_process_provider_id");
            _ = RequireObject(settings, "post_process_api_keys");
            _ = RequireObject(settings, "post_process_models");
            var providers = RequireArray(settings, "post_process_providers");
            var prompts = RequireArray(settings, "post_process_prompts");
            _ = RequireNullableString(settings, "post_process_selected_prompt_id");
            ValidateUniqueIds(providers, "post_process_providers");
            ValidateUniqueIds(prompts, "post_process_prompts");

            var hasFailurePolicy = settings.ContainsKey("post_processing_failure_policy");
            if (hasFailurePolicy)
            {
                var policy = RequireString(settings, "post_processing_failure_policy");
                if (policy is not ("insert_original" or "block" or "copy_original"))
                {
                    throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Invalid post-processing failure policy.");
                }
            }

            return new Snapshot(root, schemaVersion, hasFailurePolicy);
        }
        catch (JsonException ex)
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Handy settings JSON is invalid.", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Handy settings contain an invalid field type.", ex);
        }
    }

    private static void ValidateRequest(HandyConfigurationRequest request)
    {
        if (request.ModelId != BridgeConstants.SelectedModelId)
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Unexpected Handy model id.");
        }

        if (string.IsNullOrWhiteSpace(request.BearerToken) || request.BearerToken.Length > 4096 ||
            request.BearerToken.Any(char.IsControl))
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Bridge bearer token is invalid.");
        }

        if (!Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttp || endpoint.Host != "127.0.0.1" || endpoint.IsDefaultPort ||
            endpoint.AbsolutePath != "/v1" || !string.IsNullOrEmpty(endpoint.Query) ||
            !string.IsNullOrEmpty(endpoint.Fragment) || !string.IsNullOrEmpty(endpoint.UserInfo))
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Handy endpoint must be an explicit 127.0.0.1 HTTP /v1 URL.");
        }

        ValidateIdentifier(request.PromptId, 96, "prompt id");
        ValidateDisplayText(request.PromptName, 160, "prompt name");
        if (request.EffectiveTranslatedHotkey is not null)
        {
            try
            {
                _ = HandyHotkeyBinding.Parse(request.EffectiveTranslatedHotkey);
            }
            catch (BridgeException ex)
            {
                throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Invalid translated hotkey grammar.", ex);
            }
        }
    }

    private static void ValidateIdentifier(string value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength ||
            value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '_' or '-')))
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Invalid {field}.");
        }
    }

    private static void ValidateDisplayText(string value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Any(char.IsControl))
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Invalid {field}.");
        }
    }

    private static string ValidateSettingsPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new BridgeException("HANDY_CONFIG_UNREADABLE", "Handy settings path is empty.");
        }

        var fullPath = Path.GetFullPath(path);
        if (!string.Equals(Path.GetFileName(fullPath), "settings_store.json", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(fullPath))
        {
            throw new BridgeException("HANDY_CONFIG_UNREADABLE", "Handy settings_store.json was not found.");
        }

        RejectReparsePoint(fullPath);
        var directory = Path.GetDirectoryName(fullPath)
                        ?? throw new BridgeException("HANDY_CONFIG_UNREADABLE", "Handy settings directory is unavailable.");
        RejectReparsePoint(directory);
        return fullPath;
    }

    private static string ValidateBackupPath(string settingsPath, string backupPath)
    {
        var fullBackupPath = Path.GetFullPath(backupPath);
        var settingsDirectory = Path.GetDirectoryName(settingsPath)!;
        if (!PathEquals(settingsDirectory, Path.GetDirectoryName(fullBackupPath) ?? string.Empty) ||
            !Path.GetFileName(fullBackupPath).StartsWith("settings_store.json.", StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(fullBackupPath).EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(fullBackupPath))
        {
            throw new BridgeException("HANDY_RESTORE_FAILED", "Handy backup path is outside the settings transaction scope.");
        }

        RejectReparsePoint(fullBackupPath);
        return fullBackupPath;
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new BridgeException("HANDY_CONFIG_UNREADABLE", "Handy transaction paths must not be reparse points.");
        }
    }

    private static void EnsureInstalledHandyIsStopped(string settingsPath)
    {
        if (!PathEquals(settingsPath, Path.GetFullPath(HandyEnvironment.SettingsPath)))
        {
            return;
        }

        var running = Process.GetProcessesByName("handy");
        try
        {
            if (running.Length != 0)
            {
                throw new BridgeException("HANDY_RUNNING", "Handy must be stopped before its installed settings are changed.");
            }
        }
        finally
        {
            foreach (var process in running)
            {
                process.Dispose();
            }
        }
    }

    private static string CreateBackup(string settingsPath, byte[] bytes, string purpose)
    {
        var suffix = $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}.{purpose}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}.bak";
        var backupPath = $"{settingsPath}.{suffix}";
        WriteNewFile(backupPath, bytes);
        return backupPath;
    }

    private static void ReplaceAtomically(string settingsPath, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(settingsPath)!;
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(settingsPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            WriteNewFile(tempPath, bytes);
            File.Replace(tempPath, settingsPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            RestrictToCurrentUser(settingsPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new BridgeException("HANDY_CONFIG_WRITE_DENIED", "Handy settings could not be replaced.", ex);
        }
        catch (IOException ex)
        {
            throw new BridgeException("HANDY_TRANSACTION_FAILED", "Handy settings atomic replace failed.", ex);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static void WriteNewFile(string path, byte[] bytes)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            RestrictToCurrentUser(path);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new BridgeException("HANDY_CONFIG_WRITE_DENIED", "Handy transaction file could not be created.", ex);
        }
    }

    private static void RestrictToCurrentUser(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var user = identity.User
                   ?? throw new BridgeException("HANDY_CONFIG_WRITE_DENIED", "Current Windows user SID is unavailable.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static byte[] ReadFile(string path, string errorCode)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BridgeException(errorCode, "Handy transaction file could not be read.", ex);
        }
    }

    private static byte[] Serialize(JsonObject root)
    {
        var json = root.ToJsonString(WriteOptions) + Environment.NewLine;
        return StrictUtf8.GetBytes(json);
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool HashEquals(string left, string right)
    {
        if (left.Length != 64 || right.Length != 64)
        {
            return false;
        }

        byte[]? leftBytes = null;
        byte[]? rightBytes = null;
        try
        {
            leftBytes = Convert.FromHexString(left);
            rightBytes = Convert.FromHexString(right);
            return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
        }
        catch (FormatException)
        {
            return false;
        }
        finally
        {
            if (leftBytes is not null)
            {
                CryptographicOperations.ZeroMemory(leftBytes);
            }
            if (rightBytes is not null)
            {
                CryptographicOperations.ZeroMemory(rightBytes);
            }
        }
    }

    private static bool FixedTimeStringEquals(string? left, string right)
    {
        if (left is null)
        {
            return false;
        }

        var leftBytes = StrictUtf8.GetBytes(left);
        var rightBytes = StrictUtf8.GetBytes(right);
        try
        {
            return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(leftBytes);
            CryptographicOperations.ZeroMemory(rightBytes);
        }
    }

    private static void Set(JsonObject target, string property, string value, string path, List<HandyConfigurationChange> changes)
    {
        var before = ReadOptionalString(target, property);
        if (before == value)
        {
            return;
        }

        changes.Add(new HandyConfigurationChange(path, before ?? "absent", value));
        target[property] = value;
    }

    private static void Set(JsonObject target, string property, bool value, string path, List<HandyConfigurationChange> changes)
    {
        var before = false;
        var hasBefore = target[property] is JsonValue beforeValue && beforeValue.TryGetValue<bool>(out before);
        if (hasBefore && before == value)
        {
            return;
        }

        changes.Add(new HandyConfigurationChange(path, hasBefore ? before.ToString().ToLowerInvariant() : "absent", value.ToString().ToLowerInvariant()));
        target[property] = value;
    }

    private static JsonObject? FindUniqueById(JsonArray array, string id, string path)
    {
        JsonObject? found = null;
        foreach (var item in array)
        {
            if (item is not JsonObject candidate || ReadOptionalString(candidate, "id") != id)
            {
                continue;
            }

            if (found is not null)
            {
                throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Duplicate {path} id.");
            }
            found = candidate;
        }
        return found;
    }

    private static void ValidateUniqueIds(JsonArray array, string path)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array)
        {
            if (item is not JsonObject entry)
            {
                throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"{path} entries must be objects.");
            }
            var id = RequireString(entry, "id");
            if (!ids.Add(id))
            {
                throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Duplicate {path} id.");
            }
        }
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
                    throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Duplicate Handy field at {path}.");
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

    private static JsonObject RequireObject(JsonObject parent, string property) =>
        parent[property] as JsonObject
        ?? throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Handy field {property} must be an object.");

    private static JsonArray RequireArray(JsonObject parent, string property) =>
        parent[property] as JsonArray
        ?? throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Handy field {property} must be an array.");

    private static string RequireString(JsonObject parent, string property) =>
        parent[property] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Handy field {property} must be a string.");

    private static string? RequireNullableString(JsonObject parent, string property)
    {
        if (!parent.ContainsKey(property))
        {
            throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Handy field {property} is missing.");
        }
        return parent[property] is null ? null : RequireString(parent, property);
    }

    private static string? ReadOptionalString(JsonObject parent, string property) =>
        parent[property] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int RequireInt(JsonObject parent, string property) =>
        parent[property] is JsonValue value && value.TryGetValue<int>(out var number)
            ? number
            : throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Handy field {property} must be an integer.");

    private static bool RequireBool(JsonObject parent, string property) =>
        parent[property] is JsonValue value && value.TryGetValue<bool>(out var flag)
            ? flag
            : throw new BridgeException("HANDY_CONFIGURATION_INVALID", $"Handy field {property} must be a boolean.");

    private static bool PathEquals(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private sealed record Snapshot(JsonObject Root, int SchemaVersion, bool HasFailurePolicy);
    private sealed record Candidate(JsonObject Root, List<HandyConfigurationChange> Changes);
}
